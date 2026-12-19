import { describe, expect, it } from "vitest";
import type {
  StationBlueprint,
  StationNpcOverlay,
  StationOverlays,
} from "./station-layout-editor";
import { analyzeStationOccupancy } from "./station-occupancy";

function makeNpc(entryId: string, name: string, room: string): StationNpcOverlay {
  return {
    packId: "tacsim.cast.ceres_freeport",
    entryId,
    name,
    room,
    tier: "minor",
    role: "station",
    persona: "",
    background: "",
    speechStyle: "",
    interfaces: [],
    commandRefs: [],
    codeBound: false,
    signatoryOf: [],
  };
}

function makeBlueprint(): StationBlueprint {
  return {
    packId: "neighborhood.ceres_freeport",
    name: "Ceres Freeport",
    primaryStructureId: "struct.main",
    primarySiteId: "site.main",
    region: "region.ceres",
    setting: "ceres",
    siteKind: "site.transit",
    category: "station",
    crossPackExits: [],
    bounds: { minX: 0, minY: 0, maxX: 60, maxY: 40 },
    decks: [{ structureId: "struct.main", index: 1, name: "Concourse", zOffsetM: 0, heightM: 4 }],
    rooms: [
      {
        id: "room.market",
        name: "Exchange Floor",
        shortDesc: "Busy market hall",
        desc: "Busy market hall",
        kind: "walkable",
        access: "public",
        structureId: "struct.main",
        site: "site.main",
        floorIndex: 1,
        hasRect: true,
        rect: [0, 0, 10, 10],
        markers: [],
        tags: [],
        details: {},
      },
      {
        id: "room.bar",
        name: "Slack Line",
        shortDesc: "Crew lounge",
        desc: "Crew lounge",
        kind: "walkable",
        access: "public",
        structureId: "struct.main",
        site: "site.main",
        floorIndex: 1,
        hasRect: true,
        rect: [20, 0, 26, 5],
        markers: [],
        tags: [],
        details: {},
      },
    ],
    exits: [],
    features: [],
    items: [
      {
        id: "item.exchange_manifold",
        name: "Exchange Manifold",
        room: "room.market",
        desc: "Trading desk",
      },
    ],
  };
}

describe("station-occupancy", () => {
  it("flags unstaffed storefronts, overcrowded rooms, and orphan cast placements", () => {
    const bp = makeBlueprint();
    const overlays: StationOverlays = {
      castPackId: "tacsim.cast.ceres_freeport",
      portId: "ceres_port",
      portRooms: {},
      portOrgs: [],
      roomRoles: {},
      vendors: [],
      npcs: [
        makeNpc("n1", "A", "room.bar"),
        makeNpc("n2", "B", "room.bar"),
        makeNpc("n3", "C", "room.bar"),
        makeNpc("n4", "D", "room.bar"),
        makeNpc("n5", "Ghost", "room.deleted"),
      ],
    };

    const rep = analyzeStationOccupancy(bp, overlays);
    expect(rep.totalRooms).toBe(2);
    expect(rep.populatedRooms).toBe(2);
    expect(rep.findings.some((f) => f.code === "UNSTAFFED_STOREFRONT" && f.roomId === "room.market")).toBe(true);
    expect(rep.findings.some((f) => f.code === "OVERCROWDED_ROOM" && f.roomId === "room.bar")).toBe(true);
    expect(rep.findings.some((f) => f.code === "ORPHAN_NPC_ROOM" && f.roomId === "room.deleted")).toBe(true);
    expect(rep.rooms.find((r) => r.roomId === "room.bar")?.heatTier).toBe("crowded");
  });

  it("resolves pack-prefixed NPC room refs without falsely raising ORPHAN_NPC_ROOM", () => {
    const bp = makeBlueprint();
    const overlays: StationOverlays = {
      castPackId: "tacsim.cast.ceres_freeport",
      portId: "ceres_port",
      portRooms: {},
      portOrgs: [],
      roomRoles: {},
      vendors: [],
      npcs: [makeNpc("n1", "Factor", "neighborhood.ceres_freeport.room.market")],
    };
    const rep = analyzeStationOccupancy(bp, overlays);
    expect(rep.findings.some((f) => f.code === "ORPHAN_NPC_ROOM")).toBe(false);
    expect(rep.findings.some((f) => f.code === "UNSTAFFED_STOREFRONT")).toBe(false);
    expect(rep.rooms.find((r) => r.roomId === "room.market")?.npcCount).toBe(1);
  });
});
