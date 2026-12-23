// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen, within } from "@testing-library/svelte";
import StationLayoutStudio from "./StationLayoutStudio.svelte";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";

describe("StationLayoutStudio Port Role & Berth Gallery Audit", () => {
  it("opens Port Roles drawer, flags missing dock marker and missing role room, and repairs the marker once the author accepts", async () => {
    const doc: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "campaign_seed" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4 }] },
        },
        "room.c01_berth_gallery": {
          kind: "room",
          def: {
            name: "Berth Gallery",
            short_desc: "Gallery.",
            desc: "Berth gallery.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[0, 0], [20, 20]] },
          },
        },
        "room.c03_arrivals": {
          kind: "room",
          def: {
            name: "Arrivals",
            short_desc: "Arrivals.",
            desc: "Arrivals.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[25, 0], [45, 20]] },
          },
        },
        "exit.a": {
          kind: "exit",
          def: { from: "room.c01_berth_gallery", to: "room.c03_arrivals", names: ["In;in", "Out;out"] },
        },
      },
    };
    const cat = emptyCatalog();
    cat.ports = [
      {
        id: "ceres_port",
        venue: "Ceres Freeport",
        location: "ceres_freeport",
        area: "neighborhood.ceres_freeport",
        gallery: "neighborhood.ceres_freeport.room.c01_berth_gallery",
        rooms: {
          arrivals: "neighborhood.ceres_freeport.room.c03_arrivals",
          exchange: "neighborhood.ceres_freeport.room.c07_exchange",
        },
        orgs: ["freeport_exchange"],
        vendors: ["freeport_exchange", "occator"],
      },
    ];
    const onChange = vi.fn();

    const { rerender } = render(StationLayoutStudio, { props: { documentJson: doc, catalog: cat, onChange } });

    await fireEvent.click(screen.getByRole("button", { name: /Port Roles/i }));
    const drawer = screen.getByTestId("station-port-binding-drawer");
    expect(drawer.textContent).toContain("GALLERY_MISSING_DOCK_MARKER");
    expect(drawer.textContent).toContain("MISSING_PORT_ROLE_ROOM");

    await fireEvent.click(screen.getByRole("button", { name: /Repair Port Bindings \(1\)/i }));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as Record<string, unknown>;
    const entries = updated.entries as Record<string, Record<string, unknown>>;
    // No repair writes the room that the station lacks. The drawer names it, and the author adds it (B-055).
    expect(entries["room.c07_exchange"]).toBeUndefined();
    expect(drawer.textContent).toContain('missing room "room.c07_exchange"');
    const galleryDef = entries["room.c01_berth_gallery"]?.def as Record<string, unknown>;
    expect(galleryDef.markers).toContain("port.dock");

    // Add Room would call it room.room_3. This button gives it the id that the port names.
    await fireEvent.click(within(drawer).getByRole("button", { name: "Add room.c07_exchange" }));
    const withRoom = onChange.mock.calls[1]?.[0] as JsonValue;
    await rerender({ documentJson: withRoom, catalog: cat, onChange });
    expect(drawer.textContent).not.toContain("MISSING_PORT_ROLE_ROOM");
    expect(within(drawer).queryByRole("button", { name: /^Add room/ })).toBeNull();
  });

  it("offers a missing port room beside the release gate's next action too", async () => {
    const doc: JsonValue = {
      manifest: { id: "neighborhood.vesta", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4 }] },
        },
      },
    };
    const cat = emptyCatalog();
    cat.ports = [
      {
        id: "vesta_port",
        venue: "Vesta",
        location: "vesta",
        area: "neighborhood.vesta",
        gallery: "neighborhood.vesta.room.pad",
        rooms: {},
        orgs: [],
        vendors: [],
      },
    ];
    const onChange = vi.fn();
    render(StationLayoutStudio, { props: { documentJson: doc, catalog: cat, onChange } });

    await fireEvent.click(screen.getByTestId("station-release-gate-pill"));
    const drawer = screen.getByTestId("station-release-gate-drawer");
    await fireEvent.click(within(drawer).getByRole("button", { name: "Add room.pad" }));
    expect(Object.keys((onChange.mock.calls[0]![0] as { entries: object }).entries)).toEqual(["structure.hub", "room.pad"]);
  });

  it("renders port access readiness bar and strips extra dock markers + links gallery via Optimize Port Access", async () => {
    const doc: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "campaign_seed" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4 }] },
        },
        "room.c01_berth_gallery": {
          kind: "room",
          def: {
            name: "Berth Gallery",
            short_desc: "Gallery.",
            desc: "Berth gallery.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[0, 0], [20, 20]] },
          },
        },
        "room.c03_arrivals": {
          kind: "room",
          def: {
            name: "Arrivals",
            short_desc: "Arrivals.",
            desc: "Arrivals.",
            markers: ["port.dock"],
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[25, 0], [45, 20]] },
          },
        },
      },
    };
    const cat = emptyCatalog();
    cat.ports = [
      {
        id: "ceres_port",
        venue: "Ceres Freeport",
        location: "ceres_freeport",
        area: "neighborhood.ceres_freeport",
        gallery: "neighborhood.ceres_freeport.room.c01_berth_gallery",
        rooms: { arrivals: "neighborhood.ceres_freeport.room.c03_arrivals" },
        orgs: [],
        vendors: [],
      },
    ];
    const onChange = vi.fn();
    const onStatus = vi.fn();

    render(StationLayoutStudio, { props: { documentJson: doc, catalog: cat, onChange, onStatus } });

    await fireEvent.click(screen.getByRole("button", { name: /Port Roles/i }));
    const bar = screen.getByTestId("station-port-access-readiness-bar");
    expect(bar.textContent).toContain("Gallery Disconnected");
    expect(bar.textContent).toContain("Extra Docks: room.c03_arrivals");

    await fireEvent.click(screen.getByTestId("station-optimize-port-access-btn"));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    expect(onStatus).toHaveBeenCalledWith(expect.stringContaining("Optimized port access"));
    const updated = onChange.mock.calls[0]?.[0] as {
      entries: Record<string, { def?: { markers?: string[]; from?: string; to?: string } }>;
    };
    expect(updated.entries["room.c01_berth_gallery"]?.def?.markers).toContain("port.dock");
    expect(updated.entries["room.c03_arrivals"]?.def?.markers).toBeUndefined();
    expect(Object.values(updated.entries).map((e) => [e.def?.from, e.def?.to])).toContainEqual([
      "room.c01_berth_gallery",
      "room.c03_arrivals",
    ]);
  });
});
