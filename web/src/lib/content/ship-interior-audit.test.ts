import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeShipInterior,
  connectShipCompartments,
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
    // 480 kg / (4 berths * 2 kg/day) = 60 days
    expect(rep.crewEnduranceDays).toBe(60);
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
});
