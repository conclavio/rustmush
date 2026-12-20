import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  analyzeStationStructuralResilience,
  analyzeStationWalkability,
  findShortestRoomPath,
  linkRedundantBypassCorridor,
  repairAllWalkabilityIssues,
  repairMissingReturnExit,
} from "./station-walkability";
import { extractStationBlueprint } from "./station-layout-editor";

const SAMPLE_STATION = {
  manifest: { id: "neighborhood.test_hub", version: 1, kind: "campaign_seed", digest: "0".repeat(64) },
  entries: {
    "struct.main": {
      kind: "structure",
      def: {
        name: "Test Hub",
        floors: [
          { index: 0, name: "Berth", z_offset_m: 0, height_m: 4 },
          { index: 1, name: "Upper", z_offset_m: 4, height_m: 4 },
        ],
      },
    },
    "room.berth": {
      kind: "room",
      def: {
        name: "Berth Gallery",
        surface: { floor: ["struct.main", 0] },
        markers: ["port.dock"],
        footprint: { rect: [[0, 0], [20, 20]] },
      },
    },
    "room.concourse": {
      kind: "room",
      def: {
        name: "Concourse",
        surface: { floor: ["struct.main", 0] },
        footprint: { rect: [[15, 0], [35, 20]] }, // overlaps berth by 5x20 = 100 m2
      },
    },
    "room.trap": {
      kind: "room",
      def: {
        name: "One-Way Airlock",
        surface: { floor: ["struct.main", 1] },
        footprint: { rect: [[0, 0], [20, 20]] },
      },
    },
    "room.island": {
      kind: "room",
      def: {
        name: "Sealed Vault",
        surface: { floor: ["struct.main", 1] },
        footprint: { rect: [[30, 0], [50, 20]] },
      },
    },
    "exit.berth_to_concourse": {
      kind: "exit",
      def: { from: "room.berth", to: "room.concourse", names: ["east"] },
    },
    "exit.concourse_to_berth": {
      kind: "exit",
      def: { from: "room.concourse", to: "room.berth", names: ["west"] },
    },
    "exit.concourse_to_trap": {
      kind: "exit",
      def: { from: "room.concourse", to: "room.trap", names: ["up"] },
    },
  },
};

describe("station-walkability", () => {
  it("detects unreachable rooms, one-way traps, asymmetric exits, overlaps, and shortest cross-deck path", () => {
    const bp = extractStationBlueprint(SAMPLE_STATION)!;
    const report = analyzeStationWalkability(bp);

    expect(report.startRoomId).toBe("room.berth");
    expect(report.reachableCount).toBe(3);
    expect(report.unreachableRoomIds).toEqual(["room.island"]);
    expect(report.oneWayTrapRoomIds).toEqual(["room.trap"]);
    expect(report.asymmetricExits.length).toBe(1);
    expect(report.asymmetricExits[0]?.suggestedReturnName).toBe("down");
    expect(report.overlappingPairs.length).toBe(1);
    expect(report.overlappingPairs[0]?.overlapAreaSqM).toBe(100);
    expect(report.walkabilityScore).toBeLessThan(100);

    const path = findShortestRoomPath(bp, "room.berth", "room.trap");
    expect(path.found).toBe(true);
    expect(path.roomIds).toEqual(["room.berth", "room.concourse", "room.trap"]);
    expect(path.steps[1]?.crossDeck).toBe(true);

    // Repair missing return exit and verify trap disappears
    const fixedDoc = repairMissingReturnExit(SAMPLE_STATION, "room.concourse", "room.trap", "down");
    const fixedReport = analyzeStationWalkability(extractStationBlueprint(fixedDoc)!);
    expect(fixedReport.oneWayTrapRoomIds).toEqual([]);
    expect(fixedReport.asymmetricExits).toEqual([]);

    // One-click whole-station walkability healer fixes traps, isolated rooms, and overlaps to 100%
    const healed = repairAllWalkabilityIssues(SAMPLE_STATION);
    expect(healed.fixedCount).toBeGreaterThanOrEqual(4);
    const healedReport = analyzeStationWalkability(extractStationBlueprint(healed.doc)!);
    expect(healedReport.walkabilityScore).toBe(100);
    expect(healedReport.unreachableRoomIds).toEqual([]);
    expect(healedReport.oneWayTrapRoomIds).toEqual([]);
    expect(healedReport.asymmetricExits).toEqual([]);
    expect(healedReport.overlappingPairs).toEqual([]);
  });

  it("treats canonical mush-atlas 2-name exits as bidirectional with reverse shortest paths and 100% score", () => {
    const atlasStation = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4 }] },
        },
        "room.c01_berth": {
          kind: "room",
          def: {
            name: "Berth Gallery",
            markers: ["port.dock"],
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[0, 0], [20, 20]] },
          },
        },
        "room.c02_arrivals": {
          kind: "room",
          def: {
            name: "Arrivals",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[20, 0], [40, 20]] },
          },
        },
        "room.c03_exchange": {
          kind: "room",
          def: {
            name: "Exchange Hall",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[40, 0], [60, 20]] },
          },
        },
        "exit.c01_c02": {
          kind: "exit",
          def: {
            from: "room.c01_berth",
            to: "room.c02_arrivals",
            names: ["Arrivals <E>;e;east", "Berth <W>;w;west"],
          },
        },
        "exit.c02_c03": {
          kind: "exit",
          def: {
            from: "room.c02_arrivals",
            to: "room.c03_exchange",
            names: ["Exchange <E>;e;east", "Arrivals <W>;w;west"],
          },
        },
      },
    };

    const bp = extractStationBlueprint(atlasStation)!;
    const report = analyzeStationWalkability(bp);
    expect(report.walkabilityScore).toBe(100);
    expect(report.asymmetricExits).toEqual([]);
    expect(report.oneWayTrapRoomIds).toEqual([]);
    expect(report.unreachableRoomIds).toEqual([]);

    const backPath = findShortestRoomPath(bp, "room.c03_exchange", "room.c01_berth");
    expect(backPath.found).toBe(true);
    expect(backPath.roomIds).toEqual(["room.c03_exchange", "room.c02_arrivals", "room.c01_berth"]);
    expect(backPath.steps[0]?.exitName).toContain("Arrivals");
  });

  it("parses mush-atlas <TAG>;alias direction names and bridges a 2-room island with one single exit", () => {
    const islandStation = {
      manifest: { id: "neighborhood.island_hub", version: 1, kind: "neighborhood" },
      entries: {
        "struct.main": {
          kind: "structure",
          def: { floors: [{ index: 0, name: "Main", z_offset_m: 0, height_m: 4 }] },
        },
        "room.berth": {
          kind: "room",
          def: { name: "Berth", markers: ["port.dock"], surface: { floor: ["struct.main", 0] }, footprint: { rect: [[0, 0], [20, 20]] } },
        },
        "room.trap": {
          kind: "room",
          def: { name: "North Wing", surface: { floor: ["struct.main", 0] }, footprint: { rect: [[25, 0], [45, 20]] } },
        },
        "room.iso_a": {
          kind: "room",
          def: { name: "Iso A", surface: { floor: ["struct.main", 0] }, footprint: { rect: [[50, 0], [70, 20]] } },
        },
        "room.iso_b": {
          kind: "room",
          def: { name: "Iso B", surface: { floor: ["struct.main", 0] }, footprint: { rect: [[75, 0], [95, 20]] } },
        },
        "exit.berth_to_trap": {
          kind: "exit",
          def: { from: "room.berth", to: "room.trap", names: ["North <N>;n;north"] },
        },
        "exit.iso_pair": {
          kind: "exit",
          def: { from: "room.iso_a", to: "room.iso_b", names: ["East;e", "West;w"] },
        },
      },
    };
    const before = analyzeStationWalkability(extractStationBlueprint(islandStation)!);
    expect(before.asymmetricExits[0]?.suggestedReturnName).toBe("south");
    expect(before.unreachableRoomIds).toEqual(["room.iso_a", "room.iso_b"]);

    const healed = repairAllWalkabilityIssues(islandStation);
    expect(healed.fixedCount).toBe(2); // 1 return exit + 1 single bridge for the 2-room island
    const after = analyzeStationWalkability(extractStationBlueprint(healed.doc)!);
    expect(after.walkabilityScore).toBe(100);
    expect(after.unreachableRoomIds).toEqual([]);
  });

  it("audits shipped ceres_freeport at 100% with zero traps, excludes locked exits from public BFS, and repairs without duplicating exits (B-73)", () => {
    const ceresPath = path.resolve(
      process.cwd(),
      "../crates/tacsim/content/atlas/neighborhood.ceres_freeport.json",
    );
    const ceresDoc = JSON.parse(fs.readFileSync(ceresPath, "utf-8")) as JsonValue;
    const bp = extractStationBlueprint(ceresDoc)!;
    const rep = analyzeStationWalkability(bp);

    expect(rep.startRoomId).toBe("room.c01_berth_gallery");
    expect(rep.unreachableRoomIds).toEqual([]);
    expect(rep.oneWayTrapRoomIds).toEqual([]);
    expect(rep.asymmetricExits).toEqual([]);
    expect(rep.overlappingPairs).toEqual([]);
    expect(rep.walkabilityScore).toBe(100);

    // Locked staff exits are excluded from public pathfinding unless includeLocked=true
    expect(findShortestRoomPath(bp, "room.c01_berth_gallery", "room.c16_authority").found).toBe(false);
    expect(findShortestRoomPath(bp, "room.c01_berth_gallery", "room.c16_authority", true).found).toBe(true);
    expect(findShortestRoomPath(bp, "room.c08_chandlery", "room.c01_berth_gallery").found).toBe(true);

    // Repair on an already-bidirectional pair is a strict no-op (no duplicate exit added)
    const unchanged = repairMissingReturnExit(ceresDoc, "room.c01_berth_gallery", "room.c02_pressure", "south");
    expect(unchanged).toBe(ceresDoc);

    // Repair on a 1-name exit upgrades it in-place to 2 names instead of adding a duplicate entry
    const beforeExits = Object.values((SAMPLE_STATION as { entries: Record<string, { kind: string }> }).entries).filter(
      (e) => e.kind === "exit",
    ).length;
    const repaired = repairMissingReturnExit(SAMPLE_STATION, "room.concourse", "room.trap", "down") as {
      entries: Record<string, { kind: string; def: { names: string[] } }>;
    };
    const afterExits = Object.values(repaired.entries).filter((e) => e.kind === "exit").length;
    expect(afterExits).toBe(beforeExits);
    expect(repaired.entries["exit.concourse_to_trap"]!.def.names).toEqual(["up", "down"]);
  });

  it("audits structural articulation chokes, parallel bridge immunity, targeted bypass linking, and shipped ceres_freeport resilience", () => {
    const twoRoomLeaf: JsonValue = {
      manifest: { id: "neighborhood.leaf", version: 1, kind: "neighborhood" },
      entries: {
        "struct.main": { kind: "structure", def: { floors: [{ index: 0, name: "Main", z_offset_m: 0, height_m: 4 }] } },
        "room.dock": { kind: "room", def: { name: "Dock", markers: ["port.dock"], surface: { floor: ["struct.main", 0] }, footprint: { rect: [[0, 0], [10, 10]] } } },
        "room.hall": { kind: "room", def: { name: "Hall", surface: { floor: ["struct.main", 0] }, footprint: { rect: [[20, 0], [30, 10]] } } },
        "exit.e1": { kind: "exit", def: { from: "room.dock", to: "room.hall", names: ["e", "w"] } },
      },
    };
    const leafBefore = analyzeStationStructuralResilience(extractStationBlueprint(twoRoomLeaf));
    expect(leafBefore.articulationPoints).toHaveLength(0);
    expect(leafBefore.bridgeCorridors).toHaveLength(1);
    expect(leafBefore.recommendedBypass?.fromRoomId).toBe("room.hall");
    expect(leafBefore.recommendedBypass?.toRoomId).toBe("room.dock");

    // Wiring a parallel bypass corridor removes the single-door bridge
    const leafAfterRes = linkRedundantBypassCorridor(twoRoomLeaf);
    expect(leafAfterRes.exitId.length).toBeGreaterThan(0);
    const leafAfter = analyzeStationStructuralResilience(extractStationBlueprint(leafAfterRes.doc));
    expect(leafAfter.bridgeCorridors).toHaveLength(0);
    expect(leafAfter.redundancyPct).toBe(100);

    // Shipped Ceres Freeport runs cleanly and improves redundancy when a bypass corridor is wired
    const ceresPath = path.resolve(
      process.cwd(),
      "../crates/tacsim/content/atlas/neighborhood.ceres_freeport.json",
    );
    const ceresDoc = JSON.parse(fs.readFileSync(ceresPath, "utf-8")) as JsonValue;
    const ceresRes = analyzeStationStructuralResilience(extractStationBlueprint(ceresDoc));
    expect(ceresRes.publicRoomCount).toBeGreaterThan(5);
    expect(ceresRes.reachablePublicCount).toBe(ceresRes.publicRoomCount);
    if (ceresRes.recommendedBypass) {
      const linked = linkRedundantBypassCorridor(ceresDoc, ceresRes.articulationPoints[0]?.roomId);
      expect(linked.exitId.length).toBeGreaterThan(0);
      const afterCeres = analyzeStationStructuralResilience(extractStationBlueprint(linked.doc));
      expect(afterCeres.resilienceScore).toBeGreaterThanOrEqual(ceresRes.resilienceScore);
    }
  });
});
