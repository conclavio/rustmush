import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeArenaReadiness,
  auditArenaRoutes,
  benchmarkArenaSuite,
  healArenaGraphAndSpawns,
} from "./arena-route-audit";
import { addArenaHoldMode, addArenaKeySpot, arenaSpotNameProblem } from "./arena-studio";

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

  it("flags dangling edges, disconnected components, and out-of-zone spawns, and heals only the spawn", () => {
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
    expect(fixedCount).toBe(1);

    // The lost end of the edge is for the author, and a graph in two parts loads.
    const after = auditArenaRoutes(healed);
    expect(after?.outOfZoneSpawnCount).toBe(0);
    expect(after?.danglingEdgeCount).toBe(1);
    expect(after?.componentCount).toBe(2);
  });

  it("heals colliding out-of-zone spawns without cell stacking and normalizes headings, self-loops, and hold_ms", () => {
    const colliding: JsonValue = {
      manifest: { id: "tacsim.pack.colliding", version: 1 },
      entries: {
        "tacsim.arena.colliding": {
          kind: "arena",
          def: {
            label: "Collision Test",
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
                ["xroads", "xroads"],
              ],
            },
            modes: [{ mode: "hold", spot: "The Crossroads", radius_cells: 40, hold_ms: 12500 }],
            tanks: [
              { id: "red_1", name: "Red 1", team: "red", x: 50, y: 100, heading_mdeg: 450000, unit: "tacsim.unit.line_tank" },
              { id: "red_2", name: "Red 2", team: "red", x: 60, y: 100, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
              { id: "blue_1", name: "Blue 1", team: "blue", x: 248, y: 100, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
            ],
          },
        },
      },
    };

    const before = auditArenaRoutes(colliding)!;
    const beforeCodes = new Set(before.findings.map((f) => f.code));
    expect(beforeCodes.has("SELF_LOOP_WAYPOINT_EDGE")).toBe(true);
    expect(beforeCodes.has("INVALID_TANK_HEADING")).toBe(true);
    expect(beforeCodes.has("HOLD_MODE_INVALID_BOUNDS")).toBe(true);

    const { doc: healed, fixedCount } = healArenaGraphAndSpawns(colliding);
    expect(fixedCount).toBeGreaterThanOrEqual(6);

    const after = auditArenaRoutes(healed)!;
    expect(after.errorCount).toBe(0);
    expect(after.duplicateSpawnCellCount).toBe(0);
    expect(after.outOfZoneSpawnCount).toBe(0);
    expect(after.invalidModeCount).toBe(0);
  });

  it("leaves a DUPLICATE_WAYPOINT_EDGE, which loads, and shrinks hold radius_cells to heal HOLD_OVERLAPS_ENTRY_ZONE idempotently", () => {
    const overlapping: JsonValue = {
      manifest: { id: "tacsim.pack.overlap", version: 1 },
      entries: {
        "tacsim.arena.overlap": {
          kind: "arena",
          def: {
            label: "Overlap Test",
            cols: 256,
            rows: 256,
            cell_cm: 1000,
            entry_zones: [
              { team: "red", x0: 0, y0: 0, x1: 15, y1: 255 },
              { team: "blue", x0: 240, y0: 0, x1: 255, y1: 255 },
            ],
            key_spots: [{ name: "West Ridge", x: 18, y: 100 }],
            waypoints: {
              nodes: [
                { id: "muster_red", x: 8, y: 100 },
                { id: "ridge", x: 18, y: 100 },
                { id: "muster_blue", x: 248, y: 100 },
              ],
              edges: [
                ["muster_red", "ridge"],
                ["ridge", "muster_red"],
                ["ridge", "muster_blue"],
              ],
            },
            modes: [{ mode: "hold", spot: "West Ridge", radius_cells: 6, hold_ms: 120000 }],
            tanks: [
              { id: "red_1", name: "Red 1", team: "red", x: 8, y: 100, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
              { id: "blue_1", name: "Blue 1", team: "blue", x: 248, y: 100, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
            ],
          },
        },
      },
    };

    const before = auditArenaRoutes(overlapping)!;
    expect(before.findings.some((f) => f.code === "DUPLICATE_WAYPOINT_EDGE")).toBe(true);
    expect(before.findings.some((f) => f.code === "HOLD_OVERLAPS_ENTRY_ZONE")).toBe(true);

    const { doc: healed, fixedCount } = healArenaGraphAndSpawns(overlapping);
    expect(fixedCount).toBe(1); // the overlapping hold radius shrunk to 2
    const modes = (healed as { entries: Record<string, { def: { modes: Array<{ radius_cells: number }> } }> })
      .entries["tacsim.arena.overlap"]!.def.modes;
    expect(modes[0]!.radius_cells).toBe(2);

    const after = auditArenaRoutes(healed)!;
    expect(after.errorCount).toBe(0);
    expect(after.findings.some((f) => f.code === "DUPLICATE_WAYPOINT_EDGE")).toBe(true);
    expect(after.findings.some((f) => f.code === "HOLD_OVERLAPS_ENTRY_ZONE")).toBe(false);
    expect(healArenaGraphAndSpawns(healed).fixedCount).toBe(0);
  });

  it("heals non-numeric tank coordinates, headings, and hold mode bounds without NaN corruption", () => {
    const malformed: JsonValue = {
      manifest: { id: "tacsim.pack.nan", version: 1 },
      entries: {
        "tacsim.arena.nan": {
          kind: "arena",
          def: {
            label: "NaN Arena",
            cols: 256,
            rows: 256,
            cell_cm: 1000,
            entry_zones: [{ team: "red", x0: 0, y0: 0, x1: 15, y1: 255 }],
            key_spots: [{ name: "Center", x: 128, y: 128 }],
            waypoints: { nodes: [{ id: "muster_red", x: 8, y: 128 }], edges: [] },
            modes: [{ mode: "hold", spot: "Center", radius_cells: "bad", hold_ms: "bad" }],
            tanks: [{ id: "red_1", team: "red", x: "bad", y: "bad", heading_mdeg: "bad" }],
          },
        },
      },
    };
    const { doc: healed, fixedCount } = healArenaGraphAndSpawns(malformed);
    expect(fixedCount).toBeGreaterThanOrEqual(4);
    const def = (healed as { entries: Record<string, { def: { modes: Array<{ radius_cells: number; hold_ms: number }>; tanks: Array<{ x: number; y: number; heading_mdeg: number }> } }> }).entries["tacsim.arena.nan"]!.def;
    expect(def.tanks[0]!.x).toBe(0);
    expect(def.tanks[0]!.heading_mdeg).toBe(0);
    expect(def.modes[0]!.radius_cells).toBe(1);
    expect(def.modes[0]!.hold_ms).toBe(10000);
  });

  it("verifies all three shipped TacSim arena packs pass Grade A release readiness with zero auto-fixable defects", () => {
    const arenasRoot = path.resolve(process.cwd(), "../crates/tacsim/content/arenas");
    for (const file of ["proving_ground.json", "mars_canyon.json", "winter_valley.json"]) {
      const doc = JSON.parse(readFileSync(path.join(arenasRoot, file), "utf8")) as JsonValue;
      const rep = analyzeArenaReadiness(doc);
      expect(rep.isArenaPack, file).toBe(true);
      expect(rep.totalErrors, `${file} errors`).toBe(0);
      expect(rep.autoFixableCount, `${file} autoFixable`).toBe(0);
      expect(rep.grade, `${file} grade`).toBe("A");
      expect(rep.readyForRelease, `${file} ready`).toBe(true);
    }
  });

  it("scores an empty arena shell as faulty", () => {
    const emptyShell: JsonValue = {
      manifest: { id: "tacsim.pack.empty_arena", version: 1, kind: "campaign_seed" },
      entries: {
        "tacsim.arena.empty_shell": {
          kind: "arena",
          def: {
            label: "Empty Shell",
            cols: 256,
            rows: 256,
            cell_cm: 1000,
            entry_zones: [],
            key_spots: [],
            waypoints: { nodes: [], edges: [] },
            modes: [],
            tanks: [],
          },
        },
      },
    };
    const before = analyzeArenaReadiness(emptyShell);
    expect(before.totalErrors).toBe(5);
    expect(before.readyForRelease).toBe(false);
  });

  it("benchmarks the 3 real shipped TacSim arena packs and highlights scale, pacing, and hull-roster variety gaps", () => {
    const arenasRoot = path.resolve(process.cwd(), "../crates/tacsim/content/arenas");
    const files = ["proving_ground.json", "mars_canyon.json", "winter_valley.json"];
    const packs = files.map((file) => ({
      packId: `arenas/${file}`,
      doc: JSON.parse(readFileSync(path.join(arenasRoot, file), "utf8")) as JsonValue,
    }));

    const bench = benchmarkArenaSuite(packs);
    expect(bench.totalMaps).toBe(3);
    expect(bench.readyMapCount).toBe(3);
    expect(bench.blockedMapCount).toBe(0);
    expect(bench.totalSpawns).toBe(36);
    expect(bench.errorCount).toBe(0);
    expect(bench.coveredScaleTiers).toEqual(["medium"]);
    expect(bench.missingScaleTiers).toEqual(["compact", "large"]);
    expect(bench.coveredPacingTiers).toEqual(["standard"]);
    expect(bench.missingPacingTiers).toEqual(["rapid", "endurance"]);
    expect(bench.distinctUnitHulls).toEqual(["tacsim.unit.line_tank"]);
    expect(bench.distinctRegions).toEqual([
      "region.mars_canyon",
      "region.proving_ground",
      "region.winter_valley",
    ]);
    expect(bench.findings.map((f) => f.code)).toEqual([
      "NARROW_SCALE_VARIETY",
      "NARROW_PACING_VARIETY",
      "NARROW_UNIT_ROSTER",
    ]);
    expect(bench.warningCount).toBe(3);
    expect(bench.playlistScore).toBe(82);
    expect(bench.grade).toBe("B");
    expect(bench.markdownReport).toContain("## Arena Map Suite Diversity & Balance Benchmark");
    expect(bench.markdownReport).toContain("tacsim.arena.mars_canyon");
  });

  it("reports EMPTY_ARENA_SUITE with Grade F (0%) when no valid arena packs are provided", () => {
    const empty = benchmarkArenaSuite([]);
    expect(empty.totalMaps).toBe(0);
    expect(empty.playlistScore).toBe(0);
    expect(empty.grade).toBe("F");
    expect(empty.errorCount).toBe(1);
    expect(empty.findings[0]?.code).toBe("EMPTY_ARENA_SUITE");
  });
});

describe("arena names and modes the server refuses (B-406, B-407)", () => {
  const doc: JsonValue = {
    manifest: { id: "tacsim.arena.names", version: 1 },
    entries: {
      "tacsim.arena.names": {
        kind: "arena",
        def: { cols: 64, rows: 64, key_spots: [{ name: "The Ford", x: 10, y: 10 }], modes: [], tanks: [] },
      },
    },
  };

  it("refuses a designator, a twin in any case, and takes a plain name", () => {
    for (const bad of ["Ridge", "Bunker", "X1", "THE FORD", "Caf\u00e9"]) {
      expect(arenaSpotNameProblem(bad, ["The Ford"]), bad).not.toBeNull();
      expect(addArenaKeySpot(doc, bad, 1, 1), bad).toBe(doc);
    }
    expect(addArenaKeySpot(doc, "North Pass", 1, 1)).not.toBe(doc);
  });

  it("adds one hold at most, and reports a second one once", () => {
    const one = addArenaHoldMode(doc);
    expect(addArenaHoldMode(one)).toBe(one);
    const two = JSON.parse(JSON.stringify(one)) as { entries: Record<string, { def: { modes: unknown[] } }> };
    const modes = two.entries["tacsim.arena.names"]!.def.modes;
    modes.push(modes[0]);
    const codes = analyzeArenaReadiness(two as unknown as JsonValue).findings.filter((f) => f.code === "DUPLICATE_MODE_WORD");
    expect(codes).toHaveLength(1);
    expect(codes[0]!.severity).toBe("error");
  });
});
