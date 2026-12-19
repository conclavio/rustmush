// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import CorridorStudio from "./CorridorStudio.svelte";

function makeOuterBodiesPack(): JsonValue {
  return {
    manifest: { id: "tacsim.sky.outer_bodies", version: 1, kind: "rules_definition" },
    entries: {
      ceres_halo: {
        kind: "body",
        def: {
          outer_kind: "asteroid_cluster",
          orbit_au: 2.86563,
          period_days: 1681.861,
          phase_deg_at_epoch: 10,
          radius_km: 500,
          surface_mg: 1,
          zone: "core",
          ore_families: ["ice_ore", "metal_ore"],
          spectral_classes: ["c_type"],
          elements: [
            [73794240000, 2.767, 0.077, 10.53, 75.5, 82.0, 308.5, 0.214],
          ],
        },
      },
      uranus: {
        kind: "body",
        def: {
          outer_kind: "planet",
          orbit_au: 20.025,
          period_days: 30705.9,
          phase_deg_at_epoch: 190,
          radius_km: 25362,
          surface_mg: 887,
          elements: [
            [73794240000, 20.025, 0.047, 0.77, 74.0, 96.9, 142.2, 0.0117],
          ],
        },
      },
    },
  };
}

describe("CorridorStudio OuterBodiesStudio view", () => {
  it("renders orbital ephemeris orrery, flip-burn transit planner, and toggles asteroid cluster ores", async () => {
    const onChange = vi.fn();
    const { getByRole, getByText } = render(CorridorStudio, {
      props: {
        documentJson: makeOuterBodiesPack(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    expect(getByText(/Orbital Ephemeris Orrery/i)).toBeTruthy();
    expect(getByText(/Flip-Burn Transit Planner/i)).toBeTruthy();
    expect(getByText(/Best Window/i)).toBeTruthy();
    expect(getByText(/Propellant:/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: "strategic_ore" }));
    expect(onChange).toHaveBeenCalledTimes(1);

    // Missing epoch_ic triggers Normalize Outer Bodies one-click repair button
    await fireEvent.click(getByRole("button", { name: "Normalize Outer Bodies" }));
    expect(onChange).toHaveBeenCalledTimes(2);
  });
});
