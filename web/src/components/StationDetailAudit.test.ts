// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import StationLayoutStudio from "./StationLayoutStudio.svelte";

const STATION_EMPTY_DETAILS: JsonValue = {
  manifest: { id: "neighborhood.sample_port", version: 1, kind: "campaign_seed" },
  entries: {
    "structure.port": {
      kind: "structure",
      def: {
        name: "Sample Port",
        floors: [{ index: 1, name: "Deck 1", z_offset_m: 0, height_m: 4 }],
      },
    },
    "room.bay": {
      kind: "room",
      def: {
        name: "Docking Bay 1",
        short_desc: "Main airlock bay",
        desc: "Pressurized docking bay linking berth gantries.",
        kind: "docking",
        access: "public",
        structure: "structure.port",
        floor: 1,
        rect: [0, 0, 20, 20],
        details: {},
      },
    },
  },
};

describe("StationLayoutStudio Room Detail Coverage", () => {
  it("lists rooms without details and offers no button that writes prose for them (B-055)", async () => {
    const { getByRole, getByText, getByTestId, queryByRole } = render(StationLayoutStudio, {
      props: {
        documentJson: STATION_EMPTY_DETAILS,
        catalog: null,
        rpc: null,
        onChange: vi.fn(),
      },
    });

    await fireEvent.click(getByRole("button", { name: /Details 0%/i }));
    expect(getByText(/EMPTY_ROOM_DETAILS/i)).toBeTruthy();
    const bar = getByTestId("station-detail-readiness-bar");
    expect(bar.textContent).toContain("Detail Readiness");
    expect(bar.textContent).toContain("Uniqueness");
    expect(queryByRole("button", { name: /Seed|Polish/i })).toBeNull();
  });
});
