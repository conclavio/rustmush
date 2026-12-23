// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CorridorStudio from "./CorridorStudio.svelte";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";

describe("CorridorStudio Station Relay Coverage Cross-Checker", () => {
  it("flags relay dead-zones and orphan rooms and syncs coverage on click", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.relay.luna_ceres", version: 46, kind: "campaign_seed" },
      entries: {
        network: {
          kind: "relay_network",
          def: {
            operator_name: "Malapert Exchange",
            nodes: {
              ceres: {
                label: "Ceres relay",
                place: { pack: "neighborhood.ceres_freeport", entry: "room.c15_maintenance" },
                coverage: [
                  { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
                  { pack: "neighborhood.ceres_freeport", entry: "room.deleted_bay" },
                ],
              },
            },
            pairs: {},
          },
        },
      },
    };
    const cat = emptyCatalog();
    cat.stations = [
      {
        pack_id: "neighborhood.ceres_freeport",
        version: 4,
        latched_version: 4,
        rooms: [
          { id: "room.c01_berth_gallery", name: "Berth Gallery", zone: "", tags: [], details: [] },
          { id: "room.c03_arrivals", name: "Arrivals", zone: "", tags: [], details: [] },
          { id: "room.c15_maintenance", name: "Maintenance Spine", zone: "", tags: [], details: [] },
        ],
      },
    ];
    const onChange = vi.fn();

    render(CorridorStudio, { props: { documentJson: doc, catalog: cat, onChange } });

    const box = screen.getByTestId("relay-coverage-audit");
    expect(box.textContent).toContain("ORPHAN_COVERAGE_ROOM");
    expect(box.textContent).toContain("UNCOVERED_STATION_ROOM");

    await fireEvent.click(screen.getByRole("button", { name: "Sync Station Relay Coverage" }));
    await fireEvent.click(document.querySelector('[data-testid="heal-accept-btn"]')!);
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as Record<string, unknown>;
    const entries = updated.entries as Record<string, Record<string, unknown>>;
    const netDef = entries.network?.def as Record<string, Record<string, Record<string, unknown>>>;
    const cov = netDef.nodes?.ceres?.coverage as Array<{ pack: string; entry: string }>;
    const roomIds = cov.map((c) => c.entry).sort();
    expect(roomIds).toEqual([
      "room.c01_berth_gallery",
      "room.c03_arrivals",
      "room.c15_maintenance",
    ]);
  });

  it("displays orphan hosts and dark stations and offers no full heal", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.relay.luna_ceres", version: 46, kind: "campaign_seed" },
      entries: {
        network: {
          kind: "relay_network",
          def: {
            operator_name: "Malapert Exchange",
            nodes: {
              ceres: {
                label: "Ceres relay",
                place: { pack: "neighborhood.ceres_freeport", entry: "room.deleted_spine" },
                coverage: [
                  { pack: "neighborhood.ceres_freeport", entry: "room.c01_berth_gallery" },
                ],
              },
            },
            pairs: {},
          },
        },
      },
    };
    const cat = emptyCatalog();
    cat.stations = [
      {
        pack_id: "neighborhood.ceres_freeport",
        version: 4,
        latched_version: 4,
        rooms: [
          { id: "room.c01_berth_gallery", name: "Berth Gallery", zone: "", tags: [], details: [] },
          { id: "room.c03_arrivals", name: "Arrivals", zone: "", tags: [], details: [] },
          { id: "room.c15_maintenance", name: "Maintenance Spine", zone: "", tags: [], details: [] },
        ],
      },
      {
        pack_id: "neighborhood.vesta_outpost",
        version: 1,
        latched_version: 1,
        rooms: [
          { id: "room.v01_dock", name: "Vesta Dock", zone: "", tags: [], details: [] },
        ],
      },
    ];
    const onChange = vi.fn();

    render(CorridorStudio, { props: { documentJson: doc, catalog: cat, onChange } });

    const bar = screen.getByTestId("relay-coverage-readiness-bar");
    expect(bar.textContent).toContain("Orphan Hosts: ceres");
    expect(bar.textContent).toContain("Dark Stations: neighborhood.vesta_outpost");

    expect(screen.queryByTestId("relay-heal-coverage-btn")).toBeNull();
  });
});
