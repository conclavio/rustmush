import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { extractStationBlueprint } from "./station-layout-editor";
import { auditStationDetails, seedMissingStationDetails } from "./station-detail-audit";

const SAMPLE_STATION: JsonValue = {
  manifest: { id: "neighborhood.test_hub", version: 1, kind: "campaign_seed" },
  entries: {
    "structure.hub": {
      kind: "structure",
      def: {
        name: "Test Hub",
        floors: [{ index: 1, name: "Concourse", z_offset_m: 0, height_m: 4 }],
      },
    },
    "room.concourse": {
      kind: "room",
      def: {
        name: "Main Concourse",
        short_desc: "Central concourse",
        desc: "Wide riveted concourse corridor connecting berths and exchange counters.",
        kind: "exchange",
        access: "public",
        structure: "structure.hub",
        floor: 1,
        rect: [0, 0, 20, 20],
        details: {},
      },
    },
    "room.dock": {
      kind: "room",
      def: {
        name: "Berth 1 Airlock",
        short_desc: "Docking lock",
        desc: "Heavy umbilical collar.",
        kind: "docking",
        access: "public",
        structure: "structure.hub",
        floor: 1,
        rect: [20, 0, 40, 20],
        details: {
          seal: "Too short",
        },
      },
    },
    "item.exchange_stall": {
      kind: "item",
      def: {
        name: "Freeport Alloy Counter",
        desc: "Stock manifold",
        room: "room.concourse",
      },
    },
  },
};

describe("station-detail-audit", () => {
  it("flags empty rooms, storefront detail gaps, and short detail stubs, then seeds starter details", () => {
    const bp = extractStationBlueprint(SAMPLE_STATION);
    expect(bp).not.toBeNull();
    const rep = auditStationDetails(bp);
    expect(rep.totalRooms).toBe(2);
    expect(rep.emptyRoomCount).toBe(1);
    expect(rep.coveragePct).toBe(50);
    expect(rep.findings.some((f) => f.code === "EMPTY_ROOM_DETAILS")).toBe(true);
    expect(rep.findings.some((f) => f.code === "STOREFRONT_MISSING_DETAIL")).toBe(true);
    expect(rep.findings.some((f) => f.code === "SHORT_DETAIL_PROSE")).toBe(true);

    const { updated, seededRoomCount, addedDetailCount } = seedMissingStationDetails(
      SAMPLE_STATION,
      bp!,
    );
    expect(seededRoomCount).toBe(1);
    expect(addedDetailCount).toBe(2);

    const after = auditStationDetails(extractStationBlueprint(updated));
    expect(after.emptyRoomCount).toBe(0);
    expect(after.coveragePct).toBe(100);
    expect(after.totalDetails).toBe(3);
  });
});
