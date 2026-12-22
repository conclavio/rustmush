// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import ShipUnitStudio from "./ShipUnitStudio.svelte";

const UNIT_WITH_ISSUES: JsonValue = {
  manifest: {
    id: "tacsim.pack.test_laser",
    version: 1,
    kind: "rules_definition",
    requires: [],
  },
  entries: {
    "tacsim.unit.test_laser": {
      kind: "unit",
      def: {
        label: "Test Laser Rig",
        class: "armour",
        sections: [
          { id: "hull", internals: 200, facets: [{ id: "front", armor: 300 }] },
          { id: "turret", internals: 150, facets: [{ id: "front", armor: 250 }] },
        ],
        components: [
          { id: "beam", section: "turret", role: { kind: "weapon", weapon: "tacsim.weapon.laser_mk1" } },
          { id: "sight", section: "turret", role: { kind: "sensor", sensor: "tacsim.sensor.visual_mk1" } },
        ],
      },
    },
  },
};

describe("ShipUnitStudio Hardpoint Thermal & Manifest Audit", () => {
  it("flags missing thermal sink & manifest requires and repairs both on click", async () => {
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByText, getByTestId } = render(ShipUnitStudio, {
      props: {
        documentJson: UNIT_WITH_ISSUES,
        catalog: null,
        onChange,
        onStatus,
      },
    });

    await fireEvent.click(getByRole("button", { name: /Hardpoints/i }));
    expect(getByText(/Hardpoint Readiness:/i)).toBeTruthy();
    expect(getByText(/MISSING_THERMAL_SINK/i)).toBeTruthy();
    expect(getByText(/MISSING_MANIFEST_REQUIRES/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Auto-Tune Thermal Sink/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(
      "Tuned thermal sink to heat_max=60, dissipation=3/s.",
    );

    await fireEvent.click(getByRole("button", { name: /Sync Manifest Requires/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(2);
    expect(onStatus).toHaveBeenCalledWith(
      "Added 2 missing component pack(s) to manifest.requires.",
    );
  });

  it("renders loadout readiness scorecard and mends the heat pair and the pins, and mounts nothing", async () => {
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByTestId } = render(ShipUnitStudio, {
      props: {
        documentJson: UNIT_WITH_ISSUES,
        catalog: null,
        onChange,
        onStatus,
      },
    });

    await fireEvent.click(getByRole("button", { name: /Hardpoints/i }));
    const bar = getByTestId("unit-loadout-readiness-bar");
    expect(bar.textContent).toContain("Loadout D · 50%");
    expect(bar.textContent).toContain("EW: unprotected");

    await fireEvent.click(getByTestId("unit-heal-loadout-btn"));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(
      expect.stringContaining("Healed unit hardpoint loadout"),
    );
    const healedDoc = onChange.mock.calls[0]?.[0] as {
      manifest: { requires: Array<{ id: string }> };
      entries: {
        "tacsim.unit.test_laser": {
          def: { heat_max: number; heat_dissipation_per_s: number; components: unknown[] };
        };
      };
    };
    const healedDef = healedDoc.entries["tacsim.unit.test_laser"].def;
    expect(healedDef.heat_max).toBe(60);
    expect(healedDef.heat_dissipation_per_s).toBe(4);
    expect(healedDef.components).toHaveLength(2);
    expect(healedDoc.manifest.requires.map((r) => r.id)).toContain("tacsim.pack.laser_mk1");
  });
});
