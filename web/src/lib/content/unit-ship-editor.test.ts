import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { auditShipLogisticsRail } from "./ship-logistics-rail-audit";
import {
  addShipInteriorRoom,
  addUnitComponent,
  computeShipPerformance,
  extractUnitShipModel,
  refitUnitComponent,
  removeShipInteriorRoom,
  removeUnitComponent,
  updateSectionArmor,
  updateSectionInternals,
  updateShipLogistics,
  updateShipStowageBay,
  updateUnitIdentity,
  updateUnitMobility,
  validateUnitShipModel,
  ARMOR_DISTRIBUTION_PROFILES,
  MAX_BERTHS,
  applyArmorDistributionProfile,
  scaleUnitArmor,
  setPackVersion,
  unitClassOf,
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
    // B-394: the chip and the rail audit's table give one time for the leg.
    const leg = auditShipLogisticsRail(sampleDrayDoc()).crossings.find((c) => c.legId === "ceres_phobos")!;
    expect(Number(perf.ceresStickneyDays!.toFixed(1))).toBe(leg.durationDays);
    expect(leg.durationDays).toBe(3.3);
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

  const shipped = (name: string): JsonValue =>
    JSON.parse(
      fs.readFileSync(path.resolve(__dirname, "../../../../crates/tacsim/content/units", name), "utf8"),
    ) as JsonValue;
  const defOf = (doc: JsonValue) =>
    Object.values((doc as { entries: Record<string, { def: Record<string, unknown> }> }).entries)[0]!.def;

  it("reads a legged unit with no class as a walker, by its first mobility mode", () => {
    expect(unitClassOf({ mobility: { legged: {} } })).toBe("walker");
    expect(unitClassOf({ mobility: { legged: {}, tracked: {} } })).toBe("armour");
    expect(unitClassOf({ class: "drone", mobility: { legged: {} } })).toBe("drone");
    expect(unitClassOf({})).toBe("armour");
    expect(extractUnitShipModel(shipped("biped_mk1.json"))!.unitClass).toBe("walker");
  });

  it("keeps the interior's berth slot in step with the berths, within the loader's limit", () => {
    for (const [asked, got] of [[4, 4], [0, 1], [40, MAX_BERTHS]] as const) {
      const doc = updateShipLogistics(shipped("dray.json"), { berths: asked });
      const def = defOf(doc) as { logistics: { berths: number }; interior: { berths_slot: { maximum_items: number } } };
      expect(def.logistics.berths).toBe(got);
      expect(def.interior.berths_slot.maximum_items).toBe(got);
    }
  });

  it("never takes a facet below the one point that the loader needs", () => {
    const front = (doc: JsonValue) => extractUnitShipModel(doc)!.sections[0]!.facets[0]!.armor;
    expect(front(updateSectionArmor(sampleDrayDoc(), "hull", "front", 0))).toBe(1);
    const shrunk = extractUnitShipModel(scaleUnitArmor(sampleDrayDoc(), 0.001))!;
    expect(shrunk.sections.flatMap((s) => s.facets.map((f) => f.armor)).every((a) => a >= 1)).toBe(true);
    for (const profile of ARMOR_DISTRIBUTION_PROFILES) {
      const thin = JSON.parse(JSON.stringify(sampleDrayDoc())) as JsonValue;
      const sections = defOf(thin).sections as Array<{ facets: Array<{ armor: number }> }>;
      for (const f of sections[0]!.facets) f.armor = 1;
      const facets = extractUnitShipModel(applyArmorDistributionProfile(thin, profile.id))!.sections[0]!.facets;
      expect(facets.map((f) => f.armor), profile.id).toEqual([1, 1, 1, 1, 1]);
    }
    const bare = JSON.parse(JSON.stringify(sampleDrayDoc())) as JsonValue;
    (defOf(bare).sections as Array<{ facets: Array<{ armor: number }> }>)[0]!.facets[0]!.armor = 0;
    expect(validateUnitShipModel(extractUnitShipModel(bare)!).map((i) => i.code)).toContain("invalid_facet_armor");
  });

  it("mounts a thermal sight with the thermal channel the shipped units carry", () => {
    const sensorOf = (doc: JsonValue) =>
      (defOf(doc).components as Array<{ role: Record<string, unknown> }>).find(
        (c) => c.role.sensor === "tacsim.sensor.thermal_mk1",
      )!.role;
    const mounted = addUnitComponent(shipped("line_tank.json"), {
      id: "ir",
      section: "turret",
      roleKind: "sensor",
      refId: "tacsim.sensor.thermal_mk1",
    });
    expect(sensorOf(mounted).thermal).toEqual(sensorOf(shipped("line_tank_thermal.json")).thermal);
  });

  it("puts another part in a component's place and keeps the rest of the component (Q-53-24)", () => {
    type Comp = { id: string; section: string; role: Record<string, unknown> };
    const compsOf = (doc: JsonValue) => defOf(doc).components as Comp[];
    const tank = shipped("line_tank.json");
    const at = (kind: string) => compsOf(tank).findIndex((c) => c.role.kind === kind);
    const [gun, sight, core] = [at("weapon"), at("sensor"), at("core")];
    compsOf(tank)[gun]!.role.arc_mdeg = 90_000;

    const laser = refitUnitComponent(tank, gun, "tacsim.weapon.laser_mk1");
    const was = compsOf(tank)[gun]!;
    expect(compsOf(laser)[gun]).toEqual({ ...was, role: { ...was.role, weapon: "tacsim.weapon.laser_mk1" } });
    // The loader refuses a laser on a unit without cooling.
    expect(defOf(laser).heat_dissipation_per_s).toBeGreaterThan(0);

    // B-176: the thermal channel comes and goes with the sight.
    const thermal = refitUnitComponent(tank, sight, "tacsim.sensor.thermal_mk1");
    expect(compsOf(thermal)[sight]!.role.thermal).toEqual({ powered_permille: 650, cold_permille: 120 });
    expect("thermal" in compsOf(refitUnitComponent(thermal, sight, "tacsim.sensor.visual_mk1"))[sight]!.role).toBe(false);

    expect(compsOf(refitUnitComponent(tank, core, "tacsim.core.command"))[core]!.role.core).toBe("tacsim.core.command");
    expect(refitUnitComponent(tank, 99, "tacsim.core.command")).toBe(tank);
  });

  it("sets a pack's version, from 1", () => {
    const versionOf = (doc: JsonValue) => (doc as { manifest: { version: number } }).manifest.version;
    expect(versionOf(setPackVersion(sampleDrayDoc(), 6))).toBe(6);
    expect(versionOf(setPackVersion(sampleDrayDoc(), 0))).toBe(1);
  });
});
