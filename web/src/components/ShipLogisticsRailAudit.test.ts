// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import ShipUnitStudio from "./ShipUnitStudio.svelte";
import type { JsonValue } from "$lib/proto";

describe("ShipUnitStudio Payload Rail, Gravity-Well Landing & Corridor Crossings", () => {
  it("flags payload ceiling below stowage floor and syncs it to the rail when the author accepts", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.dray", version: 5 },
      entries: {
        "tacsim.unit.dray": {
          kind: "unit",
          def: {
            label: "Overloaded Dray",
            class: "hauler",
            sections: [
              { id: "hull", facets: [{ id: "front", armor: 120 }], internals: 600 },
            ],
            components: [],
            logistics: {
              dry_mass_t: 240,
              stowage: {
                cargo: { accepts: ["stow.bulk"], limits: { "si.mass_kg": 150000 } },
                propellant: { accepts: ["stow.propellant"], limits: { "si.mass_kg": 80000 } },
                provisions: { accepts: ["stow.provisions"], limits: { "si.mass_kg": 480 } },
              },
              berths: 2,
              occupant_allowance_kg: 100,
              payload_ceiling_kg: 181000,
              drive: {
                class: "coast_hauler",
                law: { flip: { accel_mg: 1000, exhaust_kms: 26833, landing_accel_mg: 50 } },
              },
            },
          },
        },
      },
    };
    const onChange = vi.fn();

    render(ShipUnitStudio, { props: { documentJson: doc, onChange } });

    await fireEvent.click(screen.getByRole("button", { name: /Drive & Stowage/i }));
    const box = screen.getByTestId("ship-logistics-rail-audit");
    expect(box.textContent).toContain("PAYLOAD_BELOW_STOWAGE_FLOOR");
    expect(box.textContent).toContain("Ceres OK");
    expect(box.textContent).toContain("Ceres -> Phobos");

    await fireEvent.click(screen.getByRole("button", { name: "Sync Payload Ceiling to Rail" }));
    expect(screen.getByTestId("heal-preview").textContent).toContain("payload_ceiling_kg");
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as Record<string, unknown>;
    const entries = updated.entries as Record<string, Record<string, unknown>>;
    const def = entries["tacsim.unit.dray"]?.def as Record<string, Record<string, unknown>>;
    expect(def.logistics?.payload_ceiling_kg).toBe(231000);
  });
});
