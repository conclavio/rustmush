// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import ArenaStudio from "./ArenaStudio.svelte";
import type { JsonValue } from "$lib/proto";

describe("ArenaStudio Dijkstra Road Timing & Graph Healer", () => {
  it("renders road timing diagnostics and heals split waypoint graph + out-of-zone spawn", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.mars_canyon", version: 1 },
      entries: {
        "tacsim.arena.mars_canyon": {
          kind: "arena",
          def: {
            label: "Mars Canyon",
            cols: 256,
            rows: 256,
            cell_cm: 1000,
            entry_zones: [
              { team: "red", x0: 0, y0: 0, x1: 15, y1: 255 },
              { team: "blue", x0: 240, y0: 0, x1: 255, y1: 255 },
            ],
            key_spots: [{ name: "The Crossroads", x: 128, y: 100 }],
            waypoints: {
              nodes: [
                { id: "muster_red", x: 8, y: 100 },
                { id: "xroads", x: 128, y: 100 },
                { id: "muster_blue", x: 248, y: 100 },
              ],
              edges: [
                ["muster_red", "xroads"],
                ["xroads", "ghost"],
              ],
            },
            modes: [{ mode: "hold", spot: "The Crossroads", radius_cells: 6, hold_ms: 120000 }],
            tanks: [
              { id: "red_1", name: "Red 1", team: "red", x: 55, y: 100, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
              { id: "blue_1", name: "Blue 1", team: "blue", x: 248, y: 100, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
            ],
          },
        },
      },
    };
    const onChange = vi.fn();

    render(ArenaStudio, { props: { doc, onChange } });

    const box = screen.getByTestId("arena-route-audit");
    expect(box.textContent).toContain("DANGLING_WAYPOINT_EDGE");
    expect(box.textContent).toContain("DISCONNECTED_WAYPOINT_COMPONENT");
    expect(box.textContent).toContain("SPAWN_OUTSIDE_ENTRY_ZONE");

    await fireEvent.click(
      screen.getByRole("button", { name: /Heal Waypoint Graph & Spawns/i }),
    );
    await fireEvent.click(document.querySelector('[data-testid="heal-accept-btn"]')!);
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as Record<string, Record<string, Record<string, Record<string, unknown>>>>;
    const def = updated.entries?.["tacsim.arena.mars_canyon"]?.def;
    const tanks = def?.tanks as Array<Record<string, number>>;
    expect(tanks[0]?.x).toBe(15);
    const wp = def?.waypoints as Record<string, unknown>;
    const edges = wp?.edges as Array<[string, string]>;
    expect(edges.length).toBe(2);
    expect(edges.some(([a, b]) => (a === "xroads" && b === "muster_blue") || (a === "muster_blue" && b === "xroads"))).toBe(true);
  });
});
