import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeShipInterior,
  analyzeShipInteriorResilience,
  connectShipCompartments,
  healShipInterior,
  healShipInteriorFull,
  repairShipReturnHatch,
  syncShipBerthSlotCapacity,
} from "./ship-interior-audit";

function makeCorvetteDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.corvette", version: 3, kind: "rules_definition" },
    entries: {
      "tacsim.unit.corvette": {
        kind: "unit",
        def: {
          label: "Corvette cutter",
          class: "capital",
          sections: [],
          components: [],
          logistics: {
            dry_mass_t: 240,
            berths: 4,
            occupant_allowance_kg: 100,
            payload_ceiling_kg: 181000,
            stowage: {
              cargo: { limits: { "si.mass_kg": 100000 } },
              propellant: { limits: { "si.mass_kg": 80000 } },
              provisions: { limits: { "si.mass_kg": 480 } },
            },
          },
          interior: {
            space: "airlock",
            store: "stowage",
            berths_slot: { id: "berths", maximum_items: 2 },
            rooms: [
              { id: "airlock", name: "Airlock", kind: "walkable" },
              { id: "bridge", name: "Bridge", kind: "walkable" },
              { id: "engineering", name: "Engineering", kind: "walkable" },
              { id: "stowage", name: "Stowage", kind: "store" },
            ],
            exits: [{ from: "airlock", to: "bridge", names: ["bridge"] }],
          },
        },
      },
    },
  };
}

describe("ship-interior-audit", () => {
  it("detects unreachable compartments, 1-way hatches, berth mismatch, and repairs them", () => {
    const doc = makeCorvetteDoc();
    const rep = analyzeShipInterior(doc);
    expect(rep.hasInterior).toBe(true);
    expect(rep.walkableRoomCount).toBe(3);
    expect(rep.reachableWalkableCount).toBe(2);
    expect(rep.unreachableRoomIds).toEqual(["engineering"]);
    expect(rep.asymmetricHatches).toEqual([{ fromRoomId: "airlock", toRoomId: "bridge" }]);
    expect(rep.berthsInSync).toBe(false);
    // 480 kg / (4 berths * 4 kg/day) = 30 days
    expect(rep.crewEnduranceDays).toBe(30);
    expect(rep.payloadMarginKg).toBe(120);

    const fixed1 = repairShipReturnHatch(doc, "airlock", "bridge");
    const fixed2 = connectShipCompartments(fixed1, "bridge", "engineering");
    const fixed3 = syncShipBerthSlotCapacity(fixed2);
    const clean = analyzeShipInterior(fixed3);
    expect(clean.unreachableRoomIds).toEqual([]);
    expect(clean.asymmetricHatches).toEqual([]);
    expect(clean.berthsInSync).toBe(true);
    expect(clean.readinessScore).toBe(100);
  });

  it("passes canonical bidirectional 2-name exits, gauges, bays, and stow.provisions locker with 100% readiness", () => {
    const drayP: JsonValue = {
      manifest: { id: "tacsim.pack.dray_p", version: 5, kind: "rules_definition" },
      entries: {
        "tacsim.unit.dray_p": {
          kind: "unit",
          def: {
            label: "Dray-P prospector",
            class: "hauler",
            logistics: {
              dry_mass_t: 240,
              berths: 2,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 181000,
              stowage: {
                cargo: { accepts: ["stow.bulk", "stow.ore"], limits: { "si.mass_kg": 86000 } },
                propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 80000 } },
                locker: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 480 } },
              },
            },
            interior: {
              space: "airlock",
              store: "stowage",
              berths_slot: { id: "berths", maximum_items: 2 },
              rooms: [
                { id: "airlock", name: "Airlock", kind: "walkable" },
                { id: "passage", name: "Central Passage", kind: "walkable" },
                { id: "bridge", name: "Bridge", kind: "walkable" },
                { id: "stowage", name: "Hold Stowage", kind: "store" },
                { id: "bay", name: "Vehicle Bay", kind: "bay" },
              ],
              exits: [
                { from: "airlock", to: "passage", names: ["Inner Hatch <IN>;in;inner", "Airlock <AL>;al;airlock"] },
                { from: "passage", to: "bridge", names: ["Bridge <U>;bridge;up", "Passage <D>;passage;down"] },
              ],
              gauges: {
                cargo: ["passage", "bridge"],
                locker: ["passage"],
              },
              bays: [
                {
                  room: "bay",
                  slot: { id: "rigs", maximum_items: 2 },
                  egress: { label: "stern ramp", x_cm: 0, y_cm: -3500, heading_mdeg: 180000 },
                },
              ],
            },
          },
        },
      },
    };

    const rep = analyzeShipInterior(drayP);
    expect(rep.asymmetricHatches).toEqual([]);
    expect(rep.unreachableRoomIds).toEqual([]);
    expect(rep.bayRoomCount).toBe(1);
    expect(rep.provisionsMassKg).toBe(480);
    // 480 kg / (2 berths * 4 kg/day) = 60 days
    expect(rep.crewEnduranceDays).toBe(60);
    expect(rep.errorCount).toBe(0);
    expect(rep.warningCount).toBe(0);
    expect(rep.readinessScore).toBe(100);
    expect(healShipInterior(drayP).fixedCount).toBe(0);
  });

  it("flags duplicate exit pairs, non-walkable exits, alias collisions, bad gauges/bays, and mends only what has one answer", () => {
    const broken: JsonValue = {
      manifest: { id: "tacsim.pack.broken_ship", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.unit.broken": {
          kind: "unit",
          def: {
            label: "Broken Hull",
            class: "hauler",
            logistics: {
              dry_mass_t: 150,
              berths: 4,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 100000,
              stowage: {
                cargo: { limits: { "si.mass_kg": 50000 } },
              },
            },
            interior: {
              space: "airlock",
              store: "stowage",
              berths_slot: { id: "berths", maximum_items: 2 },
              rooms: [
                { id: "airlock", name: "Airlock", kind: "walkable" },
                { id: "bridge", name: "Bridge", kind: "walkable" },
                { id: "crew", name: "Crew", kind: "walkable" },
                { id: "stowage", name: "Stowage", kind: "store" },
              ],
              exits: [
                { from: "airlock", to: "bridge", names: ["Bridge;up"] },
                { from: "bridge", to: "airlock", names: ["Airlock;down"] },
                { from: "bridge", to: "stowage", names: ["Stow;st", "Back;bk"] },
              ],
              gauges: {
                cargo: ["bridge", "stowage"],
                ghost_tank: ["bridge"],
              },
            },
          },
        },
      },
    };

    const rep = analyzeShipInterior(broken);
    const codes = new Set(rep.findings.map((f) => f.code));
    expect(codes.has("DUPLICATE_EXIT_PAIR")).toBe(true);
    expect(codes.has("EXIT_TOUCHES_NON_WALKABLE")).toBe(true);
    expect(codes.has("GAUGE_UNKNOWN_STOWAGE")).toBe(true);
    expect(codes.has("GAUGE_NON_WALKABLE_ROOM")).toBe(true);
    expect(codes.has("UNREACHABLE_COMPARTMENT")).toBe(true);

    const healed = healShipInterior(broken);
    expect(healed.fixedCount).toBe(3); // the berths, the two halves of one hatch, and its second name
    const healedExits = (
      healed.doc as {
        entries: Record<string, { def: { interior: { exits: Array<{ from: string; to: string; names: string[] }> } } }>;
      }
    ).entries["tacsim.unit.broken"]!.def.interior.exits;
    // Merging opposite 1-way exits must preserve both authored names ("Bridge;up" + "Airlock;down")
    expect(healedExits[0]?.names).toEqual(["Bridge;up", "Airlock;down"]);
    const after = analyzeShipInterior(healed.doc);
    expect(healedExits[1]).toEqual({ from: "bridge", to: "stowage", names: ["Stow;st", "Back;bk"] });
    expect(after.findings.map((f) => f.code)).toEqual([
      "EXIT_TOUCHES_NON_WALKABLE",
      "UNREACHABLE_COMPARTMENT",
      "GAUGE_NON_WALKABLE_ROOM",
      "GAUGE_UNKNOWN_STOWAGE",
    ]);
  });

  it("leaves a missing airlock and an island of rooms to the author", () => {
    const islandShip: JsonValue = {
      manifest: { id: "tacsim.pack.island_ship", version: 1 },
      entries: {
        "tacsim.unit.island": {
          kind: "unit",
          def: {
            label: "Island Ship",
            class: "hauler",
            interior: {
              space: "missing_airlock",
              rooms: [
                { id: "airlock", name: "Airlock", kind: "walkable" },
                { id: "aft_a", name: "Aft A", kind: "walkable" },
                { id: "aft_b", name: "Aft B", kind: "walkable" },
              ],
              exits: [{ from: "aft_a", to: "aft_b", names: ["Aft B", "Aft A"] }],
            },
          },
        },
      },
    };
    expect(healShipInterior(islandShip).doc).toBe(islandShip);
    expect(analyzeShipInteriorResilience(islandShip).needsHealing).toBe(false);
    expect(healShipInteriorFull(islandShip).doc).toBe(islandShip);
  });

  it("leaves two hatches between the same rooms when their names differ", () => {
    const doc = makeCorvetteDoc() as {
      entries: Record<string, { def: { logistics: { berths: number }; interior: { exits: unknown[] } } }>;
    };
    const { def } = doc.entries["tacsim.unit.corvette"]!;
    def.logistics.berths = 2;
    const hatch = { from: "airlock", to: "bridge", names: ["Bridge", "Airlock"] };
    def.interior.exits = [hatch, { from: "bridge", to: "airlock", names: ["Lock", "Ladder"] }];
    expect(healShipInterior(doc as unknown as JsonValue).fixedCount).toBe(0);
    def.interior.exits = [hatch, { from: "bridge", to: "airlock", names: ["Airlock", "Bridge"] }];
    const healed = healShipInterior(doc as unknown as JsonValue).doc as unknown as typeof doc;
    expect(healed.entries["tacsim.unit.corvette"]!.def.interior.exits).toEqual([hatch]);
  });

  it("audits shipped corvette.json at 100% with zero traps or asymmetric hatches (B-73)", () => {
    const corvettePath = path.resolve(
      process.cwd(),
      "../crates/tacsim/content/units/corvette.json",
    );
    const corvetteDoc = JSON.parse(fs.readFileSync(corvettePath, "utf-8")) as JsonValue;
    const rep = analyzeShipInterior(corvetteDoc);
    expect(rep.hasInterior).toBe(true);
    expect(rep.unreachableRoomIds).toEqual([]);
    expect(rep.asymmetricHatches).toEqual([]);
    expect(rep.errorCount).toBe(0);
    expect(rep.warningCount).toBe(0);
    expect(rep.readinessScore).toBe(100);
    expect(healShipInterior(corvetteDoc).fixedCount).toBe(0);
  });

  it("reports zero choke points on ring bulkheads, leaves a lost store and lost bays, and mends a bay's figures once", () => {
    const ringShip: JsonValue = {
      manifest: { id: "tacsim.pack.ring_ship", version: 1 },
      entries: {
        "tacsim.unit.ring_ship": {
          kind: "unit",
          def: {
            label: "Ring Ship",
            class: "capital",
            interior: {
              space: "airlock",
              store: "missing_hold",
              rooms: [
                { id: "airlock", name: "Airlock", kind: "walkable" },
                { id: "port", name: "Port Deck", kind: "walkable" },
                { id: "stbd", name: "Starboard Deck", kind: "walkable" },
                { id: "bay1", name: "Bay 1", kind: "bay" },
              ],
              exits: [
                { from: "airlock", to: "port", names: ["Port;p", "Airlock;a"] },
                { from: "port", to: "stbd", names: ["Stbd;s", "Port;p"] },
                { from: "stbd", to: "airlock", names: ["Airlock;a", "Stbd;s"] },
              ],
              bays: [
                { room: "bay1", slot: { id: "b1", maximum_items: 9 }, egress: { x_cm: 0, y_cm: 0, heading_mdeg: 0 } },
                { room: "bay1", slot: { id: "b2", maximum_items: 2 }, egress: { x_cm: 0, y_cm: 0, heading_mdeg: 0 } },
                { room: "ghost_bay", slot: { id: "b3", maximum_items: 2 }, egress: { x_cm: 0, y_cm: 0, heading_mdeg: 0 } },
              ],
            },
          },
        },
      },
    };

    const before = analyzeShipInteriorResilience(ringShip);
    expect(before.chokePointRoomIds).toEqual([]);
    expect(before.deadEndRoomIds).toEqual([]);
    expect(before.maxHopsFromAirlock).toBe(1);
    expect(before.storeRoomIssueCount).toBe(1);
    expect(before.bayConfigIssueCount).toBeGreaterThanOrEqual(2);

    const res = healShipInteriorFull(ringShip);
    expect(res.healed).toBe(true);
    expect([res.baysFixed, res.totalFixes]).toEqual([1, 1]);
    const { interior } = (res.doc as typeof ringShip & { entries: Record<string, { def: { interior: JsonValue } }> })
      .entries["tacsim.unit.ring_ship"]!.def;
    const authored = (ringShip as unknown as { entries: Record<string, { def: { interior: { bays: object[] } } }> })
      .entries["tacsim.unit.ring_ship"]!.def.interior;
    const [bay, ...others] = authored.bays;
    expect(interior).toEqual({ ...authored, bays: [{ ...bay, slot: { id: "b1", maximum_items: 4 } }, ...others] });
    expect(analyzeShipInteriorResilience(res.doc).needsHealing).toBe(false);

    const second = healShipInteriorFull(res.doc);
    expect(second.healed).toBe(false);
    expect(second.doc).toBe(res.doc);
  });
});
