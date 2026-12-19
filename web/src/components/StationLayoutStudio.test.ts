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

  it("previews room drags without spamming Undo history and jumps across decks via room selector", async () => {
    const doc = makeStationDoc() as Record<string, unknown>;
    const entries = doc.entries as Record<string, unknown>;
    entries["room.c00_cargo"] = {
      kind: "room",
      def: {
        name: "Freight Vault",
        short_desc: "Cargo hold.",
        desc: "Lower freight vault.",
        kind: "indoor",
        surface: { floor: ["structure.freeport_hub", 0] },
        footprint: { rect: [[110, 110], [160, 130]] },
        details: {},
      },
    };

    const onChange = vi.fn();
    const { container, getByLabelText, getByText } = render(StationLayoutStudio, {
      props: {
        documentJson: doc as JsonValue,
        catalog: null,
        rpc: null,
        onChange,
      },
    });

    const svg = container.querySelector("svg.blueprint-svg") as SVGSVGElement;
    expect(svg).toBeTruthy();
    svg.getBoundingClientRect = () =>
      ({
        left: 0,
        top: 0,
        width: 200,
        height: 200,
        right: 200,
        bottom: 200,
        x: 0,
        y: 0,
        toJSON: () => ({}),
      }) as DOMRect;

    const firstRoomGroup = container.querySelector("g.room-group") as SVGGElement;
    expect(firstRoomGroup).toBeTruthy();

    // Pointer down + 3 pointer moves must NOT invoke onChange mid-drag
    await fireEvent.pointerDown(firstRoomGroup, { clientX: 50, clientY: 50 });
    await fireEvent.pointerMove(svg, { clientX: 65, clientY: 50 });
    await fireEvent.pointerMove(svg, { clientX: 80, clientY: 50 });
    await fireEvent.pointerMove(svg, { clientX: 95, clientY: 50 });
    expect(onChange).toHaveBeenCalledTimes(0);

    // Releasing commits exactly ONE edit for the whole drag
    await fireEvent.pointerUp(svg);
    expect(onChange).toHaveBeenCalledTimes(1);

    // Jump to Freight Vault on Deck 0 via cross-deck quick jump
    const jumpSelect = getByLabelText("Jump to room across decks") as HTMLSelectElement;
    await fireEvent.change(jumpSelect, { target: { value: "room.c00_cargo" } });
    expect(getByText("Freight Vault")).toBeTruthy();
  });

  it("duplicates rooms without copying port.dock, renames/removes empty decks, and edits storefront manifolds inline", async () => {
    const doc = makeStationDoc() as Record<string, unknown>;
    const entries = doc.entries as Record<string, unknown>;
    entries["item.berth_manifold"] = {
      kind: "item",
      def: {
        name: "Berth Manifold",
        desc: "Cargo transfer desk.",
        room: "room.c01_berth",
      },
    };

    let currentDoc = doc as JsonValue;
    const onChange = vi.fn((next: JsonValue) => {
      currentDoc = next;
    });

    const { getByRole, getByLabelText, rerender } = render(StationLayoutStudio, {
      props: {
        documentJson: currentDoc,
        catalog: null,
        rpc: null,
        onChange,
      },
    });

    // Duplicate room.c01_berth -> creates room.c01_berth_copy without port.dock
    await fireEvent.click(getByRole("button", { name: "Duplicate Room" }));
    const dupEntries = (currentDoc as { entries: Record<string, { def: { name: string; markers?: string[] } }> }).entries;
    expect(dupEntries["room.c01_berth_copy"]).toBeTruthy();
    expect(dupEntries["room.c01_berth_copy"]!.def.name).toBe("Visiting Berth Gallery (Copy)");
    expect(dupEntries["room.c01_berth_copy"]!.def.markers).toBeUndefined();

    // Edit storefront manifold name inline before re-rendering
    await fireEvent.change(getByLabelText("Manifold item.berth_manifold name"), {
      target: { value: "Dockside Exchange Manifold" },
    });
    const mfEntries = (currentDoc as { entries: Record<string, { def: { name: string } }> }).entries;
    expect(mfEntries["item.berth_manifold"]!.def.name).toBe("Dockside Exchange Manifold");

    // Switch to empty Deck 0 (Freight Deck), rename it, then remove it
    await rerender({ documentJson: currentDoc, catalog: null, rpc: null, onChange });
    await fireEvent.click(getByRole("tab", { name: /Deck 0: Freight Deck/i }));
    await fireEvent.change(getByLabelText("Active deck name"), {
      target: { value: "Lower Cargo Deck" },
    });
    const renamedStruct = (
      currentDoc as { entries: Record<string, { def: { floors: Array<{ index: number; name: string }> } }> }
    ).entries["structure.freeport_hub"]!.def;
    expect(renamedStruct.floors.find((f) => f.index === 0)?.name).toBe("Lower Cargo Deck");

    await rerender({ documentJson: currentDoc, catalog: null, rpc: null, onChange });
    const removeDeckBtn = getByRole("button", { name: "Remove Deck" }) as HTMLButtonElement;
    expect(removeDeckBtn.disabled).toBe(false);
    await fireEvent.click(removeDeckBtn);
    const prunedStruct = (
      currentDoc as { entries: Record<string, { def: { floors: Array<{ index: number }> } }> }
    ).entries["structure.freeport_hub"]!.def;
    expect(prunedStruct.floors.some((f) => f.index === 0)).toBe(false);
  });
});
