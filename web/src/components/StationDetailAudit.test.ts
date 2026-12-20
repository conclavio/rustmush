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

describe("StationLayoutStudio Room Detail Coverage & Seeder", () => {
  it("opens detail coverage drawer, flags empty room details, and seeds starter details in one click", async () => {
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByText } = render(StationLayoutStudio, {
      props: {
        documentJson: STATION_EMPTY_DETAILS,
        catalog: null,
        rpc: null,
        onChange,
        onStatus,
      },
    });

    await fireEvent.click(getByRole("button", { name: /Details 0%/i }));
    expect(getByText(/EMPTY_ROOM_DETAILS/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Seed Missing Details/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(
      "Seeded 1 starter detail(s) across 1 empty room(s).",
    );
  });

  it("shows detail readiness bar and repairs prose/stubs/blanks in one click via Polish & Heal All Details", async () => {
    const dirty: JsonValue = {
      manifest: { id: "neighborhood.dirty_port", version: 1, kind: "campaign_seed" },
      entries: {
        "structure.port": {
          kind: "structure",
          def: {
            name: "Dirty Port",
            floors: [{ index: 1, name: "Deck 1", z_offset_m: 0, height_m: 4 }],
          },
        },
        "room.bay": {
          kind: "room",
          def: {
            name: "Docking Bay 1",
            short_desc: "",
            desc: "Pressurized docking bay linking berth gantries.",
            kind: "docking",
            access: "public",
            structure: "structure.port",
            floor: 1,
            rect: [0, 0, 20, 20],
            details: {
              "   ": "Blank keyword.",
              seal: "Short",
            },
          },
        },
      },
    };
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByRole, getByTestId } = render(StationLayoutStudio, {
      props: {
        documentJson: dirty,
        catalog: null,
        rpc: null,
        onChange,
        onStatus,
      },
    });

    await fireEvent.click(getByRole("button", { name: /Details 100%/i }));
    const bar = getByTestId("station-detail-readiness-bar");
    expect(bar.textContent).toContain("Detail Readiness");
    expect(bar.textContent).toContain("Uniqueness");

    await fireEvent.click(getByTestId("station-heal-details-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(
      expect.stringContaining("Polished station details"),
    );
    const updated = onChange.mock.calls[0]?.[0] as {
      entries: {
        "room.bay": { def: { short_desc: string; details: Record<string, string> } };
      };
    };
    expect(updated.entries["room.bay"].def.short_desc.length).toBeGreaterThan(0);
    expect(Object.keys(updated.entries["room.bay"].def.details)).toEqual(["seal"]);
    expect(updated.entries["room.bay"].def.details.seal!.length).toBeGreaterThanOrEqual(20);
  });
});
