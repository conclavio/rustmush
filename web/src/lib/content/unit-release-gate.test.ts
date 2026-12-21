import { readFileSync, readdirSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeUnitReleaseGate,
  auditCatalogUnitFleetMatrix,
  healUnitReleaseGateFull,
  isUnitPackDoc,
  type UnitCatalogPackInput,
} from "./unit-release-gate";

function makeBrokenShipDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.broken_ship", version: 1, kind: "rules_definition", requires: [] },
    entries: {
      "tacsim.unit.broken_ship": {
        kind: "unit",
        def: {
          label: "Broken Freighter",
          class: "hauler",
          sections: [
            {
              id: "hull",
              internals: 120,
              facets: [
                { id: "front", armor: 60 },
                { id: "left", armor: 50 },
                { id: "right", armor: 50 },
                { id: "rear", armor: 40 },
              ],
              consequences: [],
            },
          ],
          components: [
            { id: "laser_a", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
            { id: "laser_a", section: "ghost_section", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
          ],
          silhouettes: [
            { band: "front", width_cm: 1200, height_cm: 600, weights: [{ section: "hull", facet: "front", weight: 50 }] },
          ],
          logistics: {
            dry_mass_t: 0,
            berths: 4,
            occupant_allowance_kg: 1500,
            payload_ceiling_kg: 90000,
            stowage: {
              cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 100000, "si.volume_l": 120000 } },
              propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 5000 } },
              provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 10, "si.volume_l": 25 } },
            },
            drive: { class: "coast_hauler", law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 20 } } },
          },
          interior: {
            airlock: "room.airlock",
            berths_slot: { room: "room.airlock", maximum_items: 1 },
            rooms: [
              { id: "room.airlock", name: "Airlock", kind: "walkable", desc: "Main ship airlock." },
              { id: "room.bridge", name: "Bridge", kind: "walkable", desc: "Flight bridge." },
              { id: "room.isolated", name: "Isolated Bay", kind: "walkable", desc: "Sealed bay." },
            ],
            exits: [
              { from: "room.airlock", to: "room.bridge", name: "bridge" },
            ],
          },
        },
      },
    },
  };
}

function makeBrokenGroundTankDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.broken_tank", version: 1, kind: "rules_definition", requires: [] },
    entries: {
      "tacsim.unit.broken_tank": {
        kind: "unit",
        def: {
          label: "Broken Line Tank",
          class: "armour",
          sections: [
            {
              id: "hull",
              internals: 200,
              facets: [
                { id: "front", armor: 400 },
                { id: "left", armor: 250 },
                { id: "right", armor: 250 },
                { id: "rear", armor: 150 },
                { id: "top", armor: 100 },
              ],
              consequences: [],
            },
          ],
          components: [
            { id: "gun", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
            { id: "gun", section: "missing_turret", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
          ],
          silhouettes: [
            { band: "front", width_cm: 350, height_cm: 240, weights: [{ section: "hull", facet: "front", weight: 50 }] },
          ],
        },
      },
    },
  };
}

describe("unit-release-gate (Engine #101)", () => {
  it("flags all 4 ship pillars on a broken freighter and heals to Grade A idempotently", () => {
    const doc = makeBrokenShipDoc();
    const before = analyzeUnitReleaseGate(doc, "inner_corridor");
    expect(before.hasUnit).toBe(true);
    expect(before.isShip).toBe(true);
    expect(before.hasInterior).toBe(true);
    expect(before.hasLogistics).toBe(true);
    expect(before.readyForRelease).toBe(false);
    expect(before.errorCount).toBeGreaterThanOrEqual(3);
    expect(before.findings.some((f) => f.pillar === "loadout")).toBe(true);
    expect(before.findings.some((f) => f.pillar === "survivability")).toBe(true);
    expect(before.findings.some((f) => f.pillar === "interior")).toBe(true);
    expect(before.findings.some((f) => f.pillar === "flight")).toBe(true);

    const healed = healUnitReleaseGateFull(doc, "inner_corridor");
    expect(healed.healed).toBe(true);
    expect(healed.loadoutFixes).toBeGreaterThan(0);
    expect(healed.survivabilityFixes).toBeGreaterThan(0);
    expect(healed.flightFixes).toBeGreaterThan(0);
    expect(healed.interiorFixes).toBeGreaterThan(0);
    expect(healed.reportAfter.errorCount).toBe(0);
    expect(healed.reportAfter.readyForRelease).toBe(true);
    expect(healed.reportAfter.grade).toBe("A");
    expect(healed.reportAfter.readinessScore).toBeGreaterThanOrEqual(90);

    // Strictly idempotent on second run
    const second = healUnitReleaseGateFull(healed.doc, "inner_corridor");
    expect(second.healed).toBe(false);
    expect(second.totalActions).toBe(0);
  });

  it("adapts 50/50 weighting for ground combat units and heals idempotently to 100% Grade A", () => {
    const doc = makeBrokenGroundTankDoc();
    const before = analyzeUnitReleaseGate(doc);
    expect(before.hasUnit).toBe(true);
    expect(before.isShip).toBe(false);
    expect(before.hasInterior).toBe(false);
    expect(before.hasLogistics).toBe(false);
    expect(before.readyForRelease).toBe(false);

    const healed = healUnitReleaseGateFull(doc);
    expect(healed.healed).toBe(true);
    expect(healed.loadoutFixes).toBeGreaterThan(0);
    expect(healed.survivabilityFixes).toBeGreaterThan(0);
    expect(healed.flightFixes).toBe(0);
    expect(healed.interiorFixes).toBe(0);
    expect(healed.reportAfter.errorCount).toBe(0);
    expect(healed.reportAfter.readyForRelease).toBe(true);
    expect(healed.reportAfter.grade).toBe("A");
    expect(healed.reportAfter.readinessScore).toBe(100);

    expect(healUnitReleaseGateFull(healed.doc).healed).toBe(false);
  });

  it("handles documents with no unit definition gracefully", () => {
    const rep = analyzeUnitReleaseGate({ manifest: { id: "empty" }, entries: {} });
    expect(rep.hasUnit).toBe(false);
    expect(rep.grade).toBe("F");
    expect(rep.readyForRelease).toBe(false);
    expect(rep.findings.map((f) => f.code)).toEqual(["MISSING_UNIT_DEFINITION"]);

    const h = healUnitReleaseGateFull({ manifest: { id: "empty" }, entries: {} });
    expect(h.healed).toBe(false);
  });

  it("audits and idempotently heals all 24 shipped unit and ship packs", () => {
    const unitsDir = resolve(process.cwd(), "../crates/tacsim/content/units");
    const files = readdirSync(unitsDir)
      .filter((f) => f.endsWith(".json"))
      .sort();
    expect(files.length).toBeGreaterThanOrEqual(24);

    for (const file of files) {
      const doc = JSON.parse(readFileSync(resolve(unitsDir, file), "utf8")) as JsonValue;
      const before = analyzeUnitReleaseGate(doc, "inner_corridor");
      expect(before.hasUnit, `${file} hasUnit`).toBe(true);

      const healed = healUnitReleaseGateFull(doc, "inner_corridor");
      expect(healed.reportAfter.errorCount, `${file} errors after heal`).toBe(0);
      expect(healed.reportAfter.readyForRelease, `${file} readyForRelease`).toBe(true);
      expect(healed.reportAfter.readinessScore, `${file} score`).toBeGreaterThanOrEqual(85);

      const second = healUnitReleaseGateFull(healed.doc, "inner_corridor");
      expect(second.healed, `${file} idempotent`).toBe(false);
    }
  });

  it("audits all 24 real shipped unit & ship packs as a Grade A 6/6-class fleet and guards empty/non-unit inputs (PR 269)", () => {
    const unitsDir = resolve(process.cwd(), "../crates/tacsim/content/units");
    const files = readdirSync(unitsDir)
      .filter((f) => f.endsWith(".json"))
      .sort();
    const packs: UnitCatalogPackInput[] = files.map((file) => {
      const doc = JSON.parse(readFileSync(resolve(unitsDir, file), "utf8")) as JsonValue;
      expect(isUnitPackDoc(doc), `${file} isUnitPackDoc`).toBe(true);
      return { packId: `units/${file}`, doc };
    });

    expect(isUnitPackDoc({ manifest: { id: "non_unit" }, entries: {} })).toBe(false);
    expect(isUnitPackDoc(null)).toBe(false);

    const report = auditCatalogUnitFleetMatrix(packs, "inner_corridor");
    expect(report.totalPacks).toBe(24);
    expect(report.readyPackCount).toBe(24);
    expect(report.blockedPackCount).toBe(0);
    expect(report.shipCount).toBe(11);
    expect(report.groundCount).toBe(13);
    expect(report.interiorCount).toBe(11);
    expect(report.logisticsCount).toBe(11);
    expect(report.coveredClasses).toEqual([
      "armour",
      "capital",
      "drone",
      "hauler",
      "station",
      "vehicle",
    ]);
    expect(report.missingClasses).toEqual([]);
    expect(report.errorCount).toBe(0);
    expect(report.warningCount).toBe(0);
    expect(report.fleetScore).toBeGreaterThanOrEqual(95);
    expect(report.grade).toBe("A");
    expect(report.markdownReport).toContain("## Ship & Combat Unit Catalog Fleet Release Matrix");

    const empty = auditCatalogUnitFleetMatrix([], "inner_corridor");
    expect(empty.totalPacks).toBe(0);
    expect(empty.fleetScore).toBe(0);
    expect(empty.grade).toBe("F");
    expect(empty.findings.map((f) => f.code)).toEqual(["EMPTY_UNIT_FLEET"]);
  });
});
