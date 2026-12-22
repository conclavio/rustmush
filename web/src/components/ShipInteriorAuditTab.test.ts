// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import ShipUnitStudio from "./ShipUnitStudio.svelte";

function makeShipDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.corvette", version: 3, kind: "rules_definition" },
    entries: {
      "tacsim.unit.corvette": {
        kind: "unit",
        def: {
          label: "Corvette cutter",
          class: "capital",
          sections: [
            { id: "hull", facets: [{ id: "front", armor: 120 }], internals: 600, consequences: [{ kind: "destroy_unit" }] },
          ],
          components: [],
          logistics: {
            dry_mass_t: 240,
            berths: 4,
            occupant_allowance_kg: 100,
            payload_ceiling_kg: 181000,
            stowage: {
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
              { id: "stowage", name: "Stowage", kind: "store" },
            ],
            exits: [{ from: "airlock", to: "bridge", names: ["bridge"] }],
          },
        },
      },
    },
  };
}

describe("ShipUnitStudio Interior Audit & Hatch Repair", () => {
  it("reports crew endurance, fixes 1-way hatch, and syncs berths slot", async () => {
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByText, getByTestId } = render(ShipUnitStudio, {
      props: {
        documentJson: makeShipDoc(),
        catalog: emptyCatalog(),
        onChange,
        onStatus,
      },
    });

    await fireEvent.click(getByRole("button", { name: /Ship Interior/i }));
    // 480 kg / (4 berths * 4 kg/day) = 30d
    expect(getByText(/30d/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Fix 1-Way Hatch/i }));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByRole("button", { name: /Sync Berths Slot/i }));
    expect(getByTestId("heal-preview").textContent).toContain("berths_slot");
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(2);
  });

  it("displays interior resilience bar and repairs bays/store/ceiling/hatches via Full Heal Interior & Bays", async () => {
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByTestId } = render(ShipUnitStudio, {
      props: {
        documentJson: makeShipDoc(),
        catalog: emptyCatalog(),
        onChange,
        onStatus,
      },
    });

    await fireEvent.click(getByRole("button", { name: /Ship Interior/i }));
    const bar = getByTestId("ship-interior-resilience-bar");
    expect(bar.textContent).toContain("Resilience");
    expect(bar.textContent).toContain("Airlock Hops: max 1");

    await fireEvent.click(getByTestId("ship-heal-interior-full-btn"));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Healed ship interior"));
  });
});
