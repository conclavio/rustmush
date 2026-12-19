import { describe, expect, it } from "vitest";
import {
  analyzeStationWalkability,
  findShortestRoomPath,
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
});
