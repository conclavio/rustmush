// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import type { JsonValue } from "$lib/proto";
import StationLayoutStudio from "./StationLayoutStudio.svelte";

function makeStationDoc(): JsonValue {
  return {
    manifest: {
      id: "neighborhood.ceres_freeport",
      kind: "neighborhood",
      version: 4,
      requires: [],
      digest: "0".repeat(64),
    },
    entries: {
      "structure.freeport_hub": {
        kind: "structure",
        def: {
          floors: [
            { index: 0, name: "Freight Deck", height_m: 6, z_offset_m: 0 },
            { index: 1, name: "Public Deck", height_m: 4.5, z_offset_m: 6 },
          ],
        },
      },
      "room.c01_berth": {
        kind: "room",
        def: {
          name: "Visiting Berth Gallery",
          short_desc: "Gallery over berths.",
          desc: "Long gallery.",
          kind: "indoor",
          markers: ["port.dock"],
          surface: { floor: ["structure.freeport_hub", 1] },
          footprint: { rect: [[110, 110], [210, 125]] },
          details: {},
        },
      },
      "room.c03_arrivals": {
        kind: "room",
        def: {
          name: "Port Watch Arrivals",
          short_desc: "Arrivals hall.",
          desc: "Customs desk.",
          kind: "indoor",
          surface: { floor: ["structure.freeport_hub", 1] },
          footprint: { rect: [[110, 125], [140, 150]] },
          details: {},
        },
      },
      "exit.c01_c03": {
        kind: "exit",
        def: {
          from: "room.c01_berth",
          to: "room.c03_arrivals",
          names: ["Arrivals <N>;n", "Berth <S>;s"],
          portal: { mode: "door" },
        },
      },
    },
  };
}

describe("StationLayoutStudio component", () => {
  it("renders multi-deck blueprint rooms, allows deck creation, and emits structured mutations", async () => {
    const onChange = vi.fn();
    const { getByText, getByPlaceholderText } = render(StationLayoutStudio, {
      props: {
        documentJson: makeStationDoc(),
        catalog: null,
        rpc: null,
        onChange,
      },
    });

    expect(getByText("Deck 1: Public Deck (+6m)")).toBeTruthy();
    expect(getByText("Visiting Berth Gallery")).toBeTruthy();
    expect(getByText("Port Watch Arrivals")).toBeTruthy();

    // Add a new deck via toolbar
    const deckInput = getByPlaceholderText("New deck name");
    await fireEvent.input(deckInput, { target: { value: "Office Deck" } });
    await fireEvent.click(getByText("+ Deck"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updatedDoc = onChange.mock.calls[0]?.[0] as Record<string, unknown>;
    const entries = updatedDoc.entries as Record<string, Record<string, unknown>>;
    const structDef = entries["structure.freeport_hub"]?.def as Record<string, unknown>;
    expect((structDef.floors as unknown[]).length).toBe(3);

    // Add a counter feature to selected room
    await fireEvent.click(getByText("Add Counter"));
    expect(onChange).toHaveBeenCalledTimes(2);
  });
});
