// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import CatalogStudio from "./CatalogStudio.svelte";

function makeArenaDoc(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.proving_ground", version: 5, kind: "campaign_seed" },
    entries: {
      "tacsim.arena.proving_ground": {
        kind: "arena",
        def: {
          label: "The Proving Ground",
          pack: "tacsim.proving_ground",
          region: "region.proving_ground",
          cols: 256,
          rows: 256,
          cell_cm: 1000,
          entry_zones: [
            { team: "red", x0: 0, y0: 0, x1: 15, y1: 255 },
            { team: "blue", x0: 240, y0: 0, x1: 255, y1: 255 },
          ],
          key_spots: [{ name: "The Crossroads", x: 129, y: 97 }],
          waypoints: {
            nodes: [
              { id: "muster_red", x: 6, y: 97 },
              { id: "xroads", x: 129, y: 97 },
              { id: "muster_blue", x: 249, y: 97 },
            ],
            edges: [
              ["muster_red", "xroads"],
              ["xroads", "muster_blue"],
            ],
          },
          modes: [
            { mode: "hold", spot: "The Crossroads", radius_cells: 6, hold_ms: 120000 },
          ],
          tanks: [
            { id: "red_1", name: "Red Tank 1", team: "red", x: 6, y: 97, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
            { id: "red_2", name: "Red Tank 2", team: "red", x: 6, y: 95, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
            { id: "blue_1", name: "Blue Tank 1", team: "blue", x: 249, y: 97, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
          ],
        },
      },
    },
  };
}

describe("CatalogStudio ArenaStudio view", () => {
  it("renders tactical battlefield SVG, objective distance symmetry, and mirrors Red to Blue spawns", async () => {
    const onChange = vi.fn();
    const { getByRole, getByText } = render(CatalogStudio, {
      props: {
        documentJson: makeArenaDoc(),
        catalog: emptyCatalog(),
        onChange,
      },
    });

    expect(getByText(/Tactical Arena Map — The Proving Ground/i)).toBeTruthy();
    expect(getByText(/Objective Distance Symmetry/i)).toBeTruthy();

    await fireEvent.click(
      getByRole("button", { name: /Mirror Red to Blue Spawns/i }),
    );
    expect(onChange).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByRole("button", { name: /Add Node/i }));
    expect(onChange).toHaveBeenCalledTimes(2);

    const radiusInput = getByRole("spinbutton", { name: /Hold mode 1 radius cells/i });
    await fireEvent.change(radiusInput, { target: { value: "8" } });
    expect(onChange).toHaveBeenCalledTimes(3);
  });
});
