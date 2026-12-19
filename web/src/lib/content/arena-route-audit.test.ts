import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { auditArenaRoutes, healArenaGraphAndSpawns } from "./arena-route-audit";

describe("auditArenaRoutes & healArenaGraphAndSpawns", () => {
  it("computes balanced Dijkstra road arrival timings on a connected symmetrical arena", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.test_arena", version: 1 },
      entries: {
        "tacsim.arena.test": {
          kind: "arena",
          def: {
            label: "Test Arena",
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
                ["xroads", "muster_blue"],
              ],
            },
            modes: [{ mode: "hold", spot: "The Crossroads", radius_cells: 6, hold_ms: 120000 }],
            tanks: [
              { id: "red_1", name: "Red 1", team: "red", x: 8, y: 100, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
              { id: "blue_1", name: "Blue 1", team: "blue", x: 248, y: 100, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
            ],
          },
        },
      },
    };

    const rep = auditArenaRoutes(doc);
    expect(rep).not.toBeNull();
    expect(rep?.componentCount).toBe(1);
    expect(rep?.errorCount).toBe(0);
    expect(rep?.warningCount).toBe(0);
    expect(rep?.objectives[0]?.redRoadM).toBe(1200);
    expect(rep?.objectives[0]?.blueRoadM).toBe(1200);
    expect(rep?.objectives[0]?.redTankS).toBe(80);
    expect(rep?.objectives[0]?.balanced).toBe(true);
    expect(healArenaGraphAndSpawns(doc).fixedCount).toBe(0);
  });

  it("flags dangling edges, disconnected components, and out-of-zone spawns, then heals them", () => {
    const broken: JsonValue = {
      manifest: { id: "tacsim.pack.broken_arena", version: 1 },
      entries: {
        "tacsim.arena.broken": {
          kind: "arena",
          def: {
            label: "Split Arena",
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
                ["xroads", "ghost_node"],
              ],
            },
            modes: [{ mode: "hold", spot: "The Crossroads", radius_cells: 6, hold_ms: 120000 }],
            tanks: [
              { id: "red_1", name: "Red 1", team: "red", x: 50, y: 100, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
              { id: "blue_1", name: "Blue 1", team: "blue", x: 248, y: 100, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
            ],
          },
        },
      },
    };

    const before = auditArenaRoutes(broken);
    const codes = new Set(before?.findings.map((f) => f.code));
    expect(codes.has("DANGLING_WAYPOINT_EDGE")).toBe(true);
    expect(codes.has("DISCONNECTED_WAYPOINT_COMPONENT")).toBe(true);
    expect(codes.has("SPAWN_OUTSIDE_ENTRY_ZONE")).toBe(true);

    const { doc: healed, fixedCount } = healArenaGraphAndSpawns(broken);
    expect(fixedCount).toBe(3);

    const after = auditArenaRoutes(healed);
    expect(after?.errorCount).toBe(0);
    expect(after?.outOfZoneSpawnCount).toBe(0);
    expect(after?.componentCount).toBe(1);
    expect(after?.objectives[0]?.redReachable).toBe(true);
    expect(after?.objectives[0]?.blueReachable).toBe(true);
  });
});
