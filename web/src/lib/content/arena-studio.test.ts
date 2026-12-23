import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  ARENA_SCENARIO_PRESETS,
  addArenaWaypointNode,
  analyzeArenaPack,
  applyArenaScenarioPreset,
  mirrorRedToBlueSpawns,
  moveArenaKeySpot,
  removeArenaHoldMode,
  renameArenaKeySpot,
  setArenaNote,
  updateArenaHoldMode,
  updateArenaTankSpawn,
} from "./arena-studio";

function makeSampleArena(): JsonValue {
  return {
    manifest: { id: "tacsim.pack.proving_ground", version: 5, kind: "campaign_seed" },
    entries: {
      "tacsim.arena.proving_ground": {
        kind: "arena",
        def: {
          label: "The Proving Ground",
          pack: "tacsim.proving_ground",
          region: "region.proving_ground",
          cols: 256,
          rows: 256,
          cell_cm: 1000,
          entry_zones: [
            { team: "red", x0: 0, y0: 0, x1: 15, y1: 255 },
            { team: "blue", x0: 240, y0: 0, x1: 255, y1: 255 },
          ],
          key_spots: [
            { name: "The Crossroads", x: 128, y: 97 },
            { name: "The Ford", x: 64, y: 97 },
          ],
          waypoints: {
            nodes: [
              { id: "muster_red", x: 6, y: 97 },
              { id: "xroads", x: 128, y: 97 },
              { id: "muster_blue", x: 249, y: 97 },
            ],
            edges: [
              ["muster_red", "xroads"],
              ["xroads", "muster_blue"],
            ],
          },
          modes: [
            { mode: "hold", spot: "The Crossroads", radius_cells: 6, hold_ms: 120000 },
          ],
          tanks: [
            { id: "red_1", name: "Red Tank 1", team: "red", x: 6, y: 97, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
            { id: "red_2", name: "Red Tank 2", team: "red", x: 6, y: 95, heading_mdeg: 90000, unit: "tacsim.unit.line_tank" },
            { id: "blue_1", name: "Blue Tank 1", team: "blue", x: 249, y: 97, heading_mdeg: 270000, unit: "tacsim.unit.line_tank" },
          ],
        },
      },
    },
  };
}

describe("arena-studio", () => {
  it("analyzes waypoint connectivity, objective fairness, and unbalanced spawns", () => {
    const report = analyzeArenaPack(makeSampleArena());
    expect(report).not.toBeNull();
    expect(report!.arena.widthM).toBe(2560);
    expect(report!.connectedComponents).toBe(1);
    expect(report!.mustersConnected).toBe(true);
    expect(report!.roadNetworkKm).toBeCloseTo(2.43, 1);
    expect(report!.redCount).toBe(2);
    expect(report!.blueCount).toBe(1);
    expect(
      report!.diagnostics.some((d) => d.code === "UNBALANCED_TEAM_SPAWNS"),
    ).toBe(true);
    expect(report!.objectiveFairness[0]?.balanced).toBe(true);
  });

  it("mirrors Red team spawns symmetrically onto Blue team and moves spots/waypoints", () => {
    const mirrored = mirrorRedToBlueSpawns(makeSampleArena());
    const rep = analyzeArenaPack(mirrored)!;
    expect(rep.redCount).toBe(2);
    expect(rep.blueCount).toBe(2);
    expect(
      rep.diagnostics.some((d) => d.code === "UNBALANCED_TEAM_SPAWNS"),
    ).toBe(false);

    const movedSpot = moveArenaKeySpot(mirrored, "The Crossroads", 140, 100);
    const withWp = addArenaWaypointNode(movedSpot, "spur_north", 140, 150, "xroads");
    const tunedTank = updateArenaTankSpawn(withWp, "red_1", { x: 8, headingMdeg: 45000 });
    const finalRep = analyzeArenaPack(tunedTank)!;

    expect(
      finalRep.arena.keySpots.find((s) => s.name === "The Crossroads"),
    ).toEqual({ name: "The Crossroads", x: 140, y: 100 });
    expect(finalRep.arena.waypointNodes).toHaveLength(4);
    expect(finalRep.connectedComponents).toBe(1);
    expect(finalRep.arena.tanks.find((t) => t.id === "red_1")?.x).toBe(8);
  });

  it("flags canonical ArenaDef::check hold-zone overlap, duplicate spawn cell, self-loop edge, and updates hold mode", () => {
    const base = makeSampleArena();
    const withCollision = updateArenaTankSpawn(base, "red_2", { x: 6, y: 97 });
    const withOverlap = moveArenaKeySpot(withCollision, "The Crossroads", 18, 97);
    const badHold = updateArenaHoldMode(withOverlap, 0, {
      radiusCells: 6,
      holdMs: 90_000,
    });
    const rep = analyzeArenaPack(badHold)!;
    expect(rep.diagnostics.some((d) => d.code === "DUPLICATE_TANK_CELL")).toBe(true);
    expect(rep.diagnostics.some((d) => d.code === "HOLD_OVERLAPS_ENTRY_ZONE")).toBe(true);
    expect(rep.objectiveFairness[0]?.overlapsEntryZone).toBe(true);
    expect(rep.objectiveFairness[0]?.holdSeconds).toBe(90);

    // Shrinking radius to 2 cells clears the overlap (18 - 2 = 16 > red x1 = 15)
    const cleared = updateArenaHoldMode(badHold, 0, { radiusCells: 2 });
    const repCleared = analyzeArenaPack(cleared)!;
    expect(repCleared.diagnostics.some((d) => d.code === "HOLD_OVERLAPS_ENTRY_ZONE")).toBe(false);
    expect(repCleared.objectiveFairness[0]?.overlapsEntryZone).toBe(false);
  });

  it("guards against duplicate edges in addArenaWaypointNode and flags DUPLICATE_WAYPOINT_EDGE without double-counting road length", () => {
    const base = makeSampleArena();
    const withOnce = addArenaWaypointNode(base, "spur_north", 140, 150, "xroads");
    const withTwice = addArenaWaypointNode(withOnce, "spur_north", 140, 150, "xroads");
    const repOnce = analyzeArenaPack(withOnce)!;
    const repTwice = analyzeArenaPack(withTwice)!;
    expect(repTwice.arena.waypointEdges).toHaveLength(repOnce.arena.waypointEdges.length);

    // Inject reversed duplicate edge directly and confirm analyzer flags it without inflating roadNetworkKm
    const raw = JSON.parse(JSON.stringify(base)) as {
      entries: Record<string, { def: { waypoints: { edges: string[][] } } }>;
    };
    raw.entries["tacsim.arena.proving_ground"]!.def.waypoints.edges.push(["xroads", "muster_red"]);
    const baseKm = analyzeArenaPack(base)!.roadNetworkKm;
    const dupRep = analyzeArenaPack(raw as unknown as JsonValue)!;
    expect(dupRep.diagnostics.some((d) => d.code === "DUPLICATE_WAYPOINT_EDGE")).toBe(true);
    expect(dupRep.roadNetworkKm).toBe(baseKm);
  });

  it("enforces MAX_SPOT_NAME_BYTES using UTF-8 byte length rather than UTF-16 code units", () => {
    const raw = JSON.parse(JSON.stringify(makeSampleArena())) as {
      entries: Record<string, { def: { key_spots: Array<{ name: string; x: number; y: number }> } }>;
    };
    // 22 UTF-16 chars * 2 UTF-8 bytes each = 44 UTF-8 bytes > 40 bytes limit
    raw.entries["tacsim.arena.proving_ground"]!.def.key_spots.push({
      name: "\u00e9".repeat(22),
      x: 100,
      y: 100,
    });
    const rep = analyzeArenaPack(raw as unknown as JsonValue)!;
    expect(rep.diagnostics.some((d) => d.code === "SPOT_NAME_INVALID")).toBe(true);
  });

  it("builds every scenario preset from modes and units that the server loads (B-017)", () => {
    const units = path.resolve(__dirname, "../../../../crates/tacsim/content/units");
    const shipped = fs.readdirSync(units).map((name) => `tacsim.unit.${name.replace(/\.json$/, "")}`);
    for (const preset of ARENA_SCENARIO_PRESETS) {
      const doc = applyArenaScenarioPreset(makeSampleArena(), preset.id) as {
        entries: Record<string, { def: { modes: { mode: string }[]; tanks: { unit: string }[] } }>;
      };
      const def = doc.entries["tacsim.arena.proving_ground"]!.def;
      // The server knows one mode, and an arena declares each mode once.
      expect(def.modes.map((m) => m.mode), preset.id).toEqual(["hold"]);
      expect(def.tanks.length).toBeGreaterThan(0);
      for (const tank of def.tanks) expect(shipped, preset.id).toContain(tank.unit);
    }
  });

  it("renames a key spot together with the hold there, under a name that the server takes", () => {
    type Def = { key_spots: Array<{ name: string }>; modes?: Array<{ spot: string }>; note?: string };
    const defOf = (doc: JsonValue) =>
      (doc as unknown as { entries: Record<string, { def: Def }> }).entries["tacsim.arena.proving_ground"]!.def;
    const arena = makeSampleArena();
    const renamed = defOf(renameArenaKeySpot(arena, "The Crossroads", "Old Gate"));
    expect(renamed.key_spots.map((s) => s.name)).toEqual(["Old Gate", "The Ford"]);
    expect(renamed.modes![0]!.spot).toBe("Old Gate");
    // The name is another spot's, or reads as a designator.
    expect(renameArenaKeySpot(arena, "The Crossroads", "the ford")).toBe(arena);
    expect(renameArenaKeySpot(arena, "The Crossroads", "RA")).toBe(arena);

    // A ground without a hold is fought to elimination, and its file names no modes.
    expect("modes" in defOf(removeArenaHoldMode(arena, 0))).toBe(false);
    expect(defOf(setArenaNote(arena, "Two roads.")).note).toBe("Two roads.");
    expect("note" in defOf(setArenaNote(setArenaNote(arena, "x"), ""))).toBe(false);
  });
});
