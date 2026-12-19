// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";
import StationLayoutStudio from "./StationLayoutStudio.svelte";

function makeStationDoc(): JsonValue {
  return {
    manifest: { id: "neighborhood.ceres_freeport", version: 4, kind: "neighborhood" },
    entries: {
      "struct.main": {
        kind: "structure",
        def: {
          name: "Main Ring",
          floors: [{ index: 1, name: "Concourse", z_offset_m: 0, height_m: 4 }],
        },
      },
      "room.market": {
        kind: "room",
        def: {
          name: "Exchange Floor",
          short_desc: "Busy trading hall.",
          desc: "Busy trading hall with bulk kiosks.",
          surface: { floor: ["struct.main", 1] },
          footprint: { rect: [[0, 0], [16, 12]] },
        },
      },
      "item.kiosk": {
        kind: "item",
        def: {
          name: "Exchange Manifold",
          room: "room.market",
          short_desc: "Trading manifold.",
        },
      },
    },
  };
}

describe("StationLayoutStudio Occupancy Heatmap & Staffing Audit", () => {
  it("opens occupancy audit drawer, reports unstaffed storefront, and toggles floorplan heatmap", async () => {
    const { getByLabelText, getByRole, getByText } = render(StationLayoutStudio, {
      props: {
        documentJson: makeStationDoc(),
        catalog: emptyCatalog(),
        onChange: vi.fn(),
      },
    });

    await fireEvent.click(getByRole("button", { name: /Occupancy \d+%/i }));
    expect(getByText(/Station Occupancy Audit/i)).toBeTruthy();
    expect(getByText(/UNSTAFFED_STOREFRONT/i)).toBeTruthy();

    const heatToggle = getByLabelText(/Occupancy Heatmap/i) as HTMLInputElement;
    await fireEvent.click(heatToggle);
    expect(heatToggle.checked).toBe(true);
  });
});
