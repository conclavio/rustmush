import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  addShipInteriorRoom,
  addUnitComponent,
  computeShipPerformance,
  extractUnitShipModel,
  removeShipInteriorRoom,
  removeUnitComponent,
  updateSectionArmor,
  updateSectionInternals,
  updateShipLogistics,
  updateShipStowageBay,
  updateUnitIdentity,
  updateUnitMobility,
  validateUnitShipModel,
} from "./unit-ship-editor";

function sampleDrayDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.dray", version: 5, kind: "rules_definition", requires: [], digest: "0".repeat(64) },
    entries: {
      "tacsim.unit.dray": {
        kind: "unit",
        def: {
          label: "Dray-class bulk hauler",
          class: "hauler",
          sections: [
            {
              id: "hull",
              facets: [
                { id: "front", armor: 120 },
                { id: "left", armor: 80 },
                { id: "right", armor: 80 },
                { id: "rear", armor: 60 },
                { id: "top", armor: 60 },
              ],
              internals: 600,
              consequences: [{ kind: "destroy_unit" }],
            },
            {
              id: "hold",
              facets: [{ id: "left", armor: 60 }, { id: "right", armor: 60 }],
              internals: 400,
              consequences: [{ kind: "slow", percent: 75 }],
            },
          ],
          components: [
            {
              id: "power",
              section: "hull",
              role: { kind: "power", plant: "tacsim.plant.hauler_mk1", capability: "tacsim.power" },
            },
          ],
          mobility: { tracked: { max_speed_cms: 0, accel_cms2: 100, brake_cms2: 200, turn_rate_mdeg_s: 1000 } },
          facets: [
            { band: "front", sections: [{ section: "hull", weight: 100 }] },
            { band: "left", sections: [{ section: "hull", weight: 50 }, { section: "hold", weight: 50 }] },
          ],
          silhouettes: [
            { band: "front", width_cm: 1800, height_cm: 1600 },
            { band: "left", width_cm: 6000, height_cm: 1600 },
          ],
          sensor_height_cm: 1500,
          heat_max: 1000,
          heat_dissipation_per_s: 30,
          logistics: {
            dry_mass_t: 240,
            berths: 2,
            occupant_allowance_kg: 100,
            payload_ceiling_kg: 181000,
            stowage: {
              cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 120000 } },
              propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 80000 } },
            },
            drive: {
              class: "coast_hauler",
              law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 50 } },
            },
          },
          interior: {
            space: "airlock",
            store: "stowage",
            rooms: [
              { id: "airlock", name: "Airlock", kind: "walkable", short_desc: "Lock.", desc: "Airlock.", details: {} },
              { id: "bridge", name: "Bridge", kind: "walkable", short_desc: "Bridge.", desc: "Couches.", details: {} },
              { id: "stowage", name: "Stowage", kind: "store", short_desc: "Hold.", desc: "Cargo hold.", details: {} },
            ],
            exits: [{ from: "airlock", to: "bridge", names: ["Bridge <U>;u", "Airlock <D>;d"] }],
          },
        },
      },
    },
  };
}

describe("Ship & Combat Unit Designer model", () => {
  it("extracts ship sections, computes Tsiolkovsky delta-v & flip-burn transit, and validates cleanly", () => {
    const model = extractUnitShipModel(sampleDrayDoc())!;
    expect(model).not.toBeNull();
    expect(model.isShip).toBe(true);
    expect(model.totalArmor).toBe(520);
    expect(model.totalInternals).toBe(1000);
    expect(model.interiorRooms).toHaveLength(3);
    expect(validateUnitShipModel(model)).toEqual([]);

    const perf = computeShipPerformance(model);
    expect(perf.hasDrive).toBe(true);
    expect(perf.propellantMassT).toBe(80);
    expect(perf.wetMassT).toBeCloseTo(421, 1);
    expect(perf.loadedDeltaVKms).toBeGreaterThan(5000);
    expect(perf.ceresStickneyDays).not.toBeNull();
    expect(perf.ceresStickneyDays!).toBeGreaterThan(4);
    expect(perf.ceresStickneyDays!).toBeLessThan(6);
  });

  it("mutates armor, internals, hardpoints, mobility, logistics, stowage, and interior compartments", () => {
    let doc = updateUnitIdentity(sampleDrayDoc(), { label: "Dray Mk2", heatMax: 1200 });
    doc = updateSectionArmor(doc, "hull", "front", 200);
    doc = updateSectionInternals(doc, "hull", 700);
    doc = addUnitComponent(doc, {
      id: "dorsal_laser",
      section: "hull",
      roleKind: "weapon",
      refId: "tacsim.weapon.laser_mk1",
    });
    doc = updateUnitMobility(doc, { maxSpeedCms: 800 });
    doc = updateShipLogistics(doc, { dryMassT: 260, accelMg: 2000, berths: 4 });
    doc = updateShipStowageBay(doc, "propellant", { maxMassKg: 100000 });

    const addedRoom = addShipInteriorRoom(doc, {
      name: "Medbay",
      connectFrom: "bridge",
    });
    doc = addedRoom.doc;
    expect(addedRoom.roomId).toBe("medbay");

    let model = extractUnitShipModel(doc)!;
    expect(model.label).toBe("Dray Mk2");
    expect(model.totalArmor).toBe(600);
    expect(model.totalInternals).toBe(1100);
    expect(model.components).toHaveLength(2);
    expect(model.accelMg).toBe(2000);
    expect(model.berths).toBe(4);
    expect(model.interiorRooms).toHaveLength(4);
    expect(validateUnitShipModel(model)).toEqual([]);

    // Removing a component and room cleanly updates counts
    doc = removeUnitComponent(doc, 1);
    doc = removeShipInteriorRoom(doc, "medbay");
    model = extractUnitShipModel(doc)!;
    expect(model.components).toHaveLength(1);
    expect(model.interiorRooms).toHaveLength(3);
  });

  it("flags duplicate sections/components, seeds zero thermal sink on laser mount, and scrubs interior gauges on room removal", () => {
    const base = JSON.parse(JSON.stringify(sampleDrayDoc())) as {
      entries: Record<string, { def: Record<string, unknown> }>;
    };
    const def = base.entries["tacsim.unit.dray"]!.def;
    def.heat_max = 0;
    def.heat_dissipation_per_s = 0;
    (def.interior as Record<string, unknown>).gauges = { cargo: ["airlock", "bridge"] };

    // Mounting laser_mk1 when heat_max is 0 must auto-seed positive thermal sink
    const withLaser = addUnitComponent(base as unknown as JsonValue, {
      id: "power",
      section: "hull",
      roleKind: "weapon",
      refId: "tacsim.weapon.laser_mk1",
    });
    const laserModel = extractUnitShipModel(withLaser)!;
    expect(laserModel.components[1]?.id).toBe("power_2");
    expect(laserModel.heatMax).toBe(100);
    expect(laserModel.heatDissipationPerS).toBe(10);
    expect(validateUnitShipModel(laserModel)).toEqual([]);

    // Removing 'bridge' must scrub it from interior.gauges.cargo
    const pruned = removeShipInteriorRoom(withLaser, "bridge") as {
      entries: Record<string, { def: { interior: { gauges: { cargo: string[] } } } }>;
    };
    expect(pruned.entries["tacsim.unit.dray"]!.def.interior.gauges.cargo).toEqual(["airlock"]);

    // Duplicate section & component IDs are flagged as errors
    const dupDef = JSON.parse(JSON.stringify(sampleDrayDoc())) as {
      entries: Record<string, { def: { sections: Array<Record<string, unknown>>; components: Array<Record<string, unknown>> } }>;
    };
    dupDef.entries["tacsim.unit.dray"]!.def.sections.push({ id: "hull", facets: [], internals: 100 });
    dupDef.entries["tacsim.unit.dray"]!.def.components.push({
      id: "power",
      section: "hull",
      role: { kind: "core", core: "tacsim.core.line" },
    });
    const dupIssues = validateUnitShipModel(extractUnitShipModel(dupDef as unknown as JsonValue)!);
    expect(dupIssues.some((i) => i.code === "duplicate_section_id")).toBe(true);
    expect(dupIssues.some((i) => i.code === "duplicate_component_id")).toBe(true);
  });

  it("guards non-finite numeric patches and preserves doc ref on missing interior room removal", () => {
    const doc = sampleDrayDoc();
    expect(updateSectionArmor(doc, "hull", "front", Number.NaN)).toBe(doc);
    expect(updateSectionInternals(doc, "hull", Number.POSITIVE_INFINITY)).toBe(doc);
    expect(removeShipInteriorRoom(doc, "nonexistent_room")).toBe(doc);

    const patchedId = updateUnitIdentity(doc, { sensorHeightCm: Number.NaN, heatMax: Number.NaN });
    const parsedId = extractUnitShipModel(patchedId)!;
    expect(parsedId.sensorHeightCm).toBe(1500);
    expect(parsedId.heatMax).toBe(1000);
  });

  it("refuses creating partial logistics or interior blocks on ground unit line_tank (B-76)", () => {
    const tankPath = path.resolve(process.cwd(), "../crates/tacsim/content/units/line_tank.json");
    const lineTankDoc = JSON.parse(fs.readFileSync(tankPath, "utf-8")) as JsonValue;
    expect(updateShipLogistics(lineTankDoc, { accelMg: 250 })).toBe(lineTankDoc);
    const addRes = addShipInteriorRoom(lineTankDoc, { name: "Bogus Deck" });
    expect(addRes.doc).toBe(lineTankDoc);
    expect(addRes.roomId).toBe("");
  });
});
