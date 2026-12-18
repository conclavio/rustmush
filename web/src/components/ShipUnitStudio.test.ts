// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import type { JsonValue } from "$lib/proto";
import ShipUnitStudio from "./ShipUnitStudio.svelte";

function makeCorvetteDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.corvette", version: 3, kind: "rules_definition", requires: [], digest: "0".repeat(64) },
    entries: {
      "tacsim.unit.corvette": {
        kind: "unit",
        def: {
          label: "Corvette patrol cutter",
          class: "capital",
          sections: [
            {
              id: "hull",
              facets: [{ id: "front", armor: 120 }, { id: "rear", armor: 60 }],
              internals: 600,
              consequences: [{ kind: "destroy_unit" }],
            },
          ],
          components: [],
          facets: [{ band: "front", sections: [{ section: "hull", weight: 100 }] }],
          silhouettes: [
            { band: "front", width_cm: 1800, height_cm: 1600 },
            { band: "left", width_cm: 6000, height_cm: 1600 },
            { band: "top", width_cm: 6000, height_cm: 1800 },
          ],
          logistics: {
            dry_mass_t: 240,
            berths: 2,
            payload_ceiling_kg: 181000,
            stowage: {
              propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 80000 } },
            },
            drive: { class: "patrol_corvette", law: { flip: { accel_mg: 3000, exhaust_kms: 29394, landing_accel_mg: 500 } } },
          },
          interior: {
            space: "airlock",
            store: "stowage",
            rooms: [{ id: "airlock", name: "Cutter Airlock", kind: "walkable", short_desc: "Lock", desc: "Lock", details: {} }],
            exits: [],
          },
        },
      },
    },
  };
}

describe("ShipUnitStudio component", () => {
  it("renders ship telemetry, allows mounting a weapon, and adds interior compartments", async () => {
    const onChange = vi.fn();
    const { getByText, getByPlaceholderText } = render(ShipUnitStudio, {
      props: {
        documentJson: makeCorvetteDoc(),
        onChange,
      },
    });

    expect(getByText("Spacecraft")).toBeTruthy();
    expect(getByText("Section: hull")).toBeTruthy();

    await fireEvent.click(getByText("Hardpoints & Mobility (0)"));
    await fireEvent.click(getByText("Mount Component"));
    expect(onChange).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByText("Ship Interior (1)"));
    await fireEvent.input(getByPlaceholderText("e.g. Medbay"), { target: { value: "Combat Bridge" } });
    await fireEvent.click(getByText("Add Compartment"));
    expect(onChange).toHaveBeenCalledTimes(2);
  });
});
