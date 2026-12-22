import fs from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import {
  autoArrangeStationDeck,
  autoPackAndRepairStationGeometry,
  stampStationWingTemplate,
  type StationWingKind,
} from "./station-autolayout";
import {
  addStationExit,
  buildStationOverlays,
  duplicateStationRoom,
  extractStationBlueprint,
  removeStationRoom,
  stationRoomRemovalWarnings,
  updateStationRoomRect,
  validateStationBlueprint,
} from "./station-layout-editor";
import { analyzeStationReleaseGate, healStationReleaseGateFull } from "./station-release-gate";
import { parseCatalog, type CatalogData, type PortCatalogEntry } from "./store";

// The rules here follow crates/mush-atlas/src/validate.rs, which judges the shipped packs clean.
type Def = Record<string, any>; // eslint-disable-line @typescript-eslint/no-explicit-any
type Pack = { manifest: Def; entries: Record<string, { kind: string; def: Def }> };

const CONTENT = path.resolve(process.cwd(), "../crates/tacsim/content");
const read = (rel: string): JsonValue =>
  JSON.parse(fs.readFileSync(path.join(CONTENT, rel), "utf8")) as JsonValue;
const FILES = fs
  .readdirSync(path.join(CONTENT, "atlas"))
  .filter((f) => f.startsWith("neighborhood.") && f.endsWith(".json"));
const SHIPPED: Array<[string, JsonValue]> = FILES.map((f) => [f, read(`atlas/${f}`)]);
const CERES = read("atlas/neighborhood.ceres_freeport.json");
const LANE = read("lane/ceres_phobos.json");

function laneCatalog(): CatalogData {
  const ports: PortCatalogEntry[] = [];
  for (const [id, e] of Object.entries((LANE as unknown as Pack).entries)) {
    if (e.kind !== "port") continue;
    const { venue, location, area, gallery, rooms } = e.def;
    ports.push({ id, venue, location, area, gallery, rooms: rooms ?? {}, orgs: [], vendors: [] });
  }
  return { ...parseCatalog({ packs: [] } as JsonValue), ports };
}

const errorsOf = (doc: JsonValue) =>
  validateStationBlueprint(extractStationBlueprint(doc)!).filter((i) => i.severity === "error");
const edited = (change: (entries: Pack["entries"]) => void): JsonValue => {
  const copy = structuredClone(CERES) as unknown as Pack;
  change(copy.entries);
  return copy as unknown as JsonValue;
};

describe("shipped station packs (53a, B-154)", () => {
  it("have no error, are ready, and come back unchanged from every healer", () => {
    expect(SHIPPED.length).toBeGreaterThanOrEqual(17);
    const catalog = laneCatalog();
    for (const [file, doc] of SHIPPED) {
      expect(errorsOf(doc), file).toEqual([]);
      for (const cat of [null, catalog]) {
        expect(analyzeStationReleaseGate(doc, cat).readyForRelease, file).toBe(true);
        expect(healStationReleaseGateFull(doc, cat).doc, file).toBe(doc);
      }
      expect(autoPackAndRepairStationGeometry(doc).doc, file).toBe(doc);
    }
  });

  it("warn only of the relay compounds that no dock opens on", () => {
    const warned = SHIPPED.filter(([, doc]) =>
      validateStationBlueprint(extractStationBlueprint(doc)!).some((i) => i.code === "no_public_way"),
    ).map(([file]) => file);
    expect(warned).toEqual([
      "neighborhood.kirkwood_depot.json",
      "neighborhood.malapert_exchange.json",
      "neighborhood.mercury_relay.json",
    ]);
  });
});

describe("the release gate refuses what the atlas validator refuses (53a, B-154)", () => {
  const cases: Array<[string, JsonValue]> = [
    ["outside_hull", edited((e) => (e["room.c07_exchange"]!.def.footprint.rect = [[0, 0], [10, 10]]))],
    ["room_budget", edited((e) => (e.neighborhood!.def.room_budget.maximum = 3))],
    ["invalid_exit_mode", edited((e) => (e["exit.c03_c14"]!.def.portal.mode = "lift"))],
    ["unlocked_restricted_room", edited((e) => (e["room.c03_arrivals"]!.def.access = "restricted"))],
    ["dangling_feature_room", edited((e) => (e["feature.counter_c07"]!.def.room = "room.gone"))],
    [
      "room_overlap",
      edited((e) => {
        e["room.c03_arrivals"]!.def.footprint.rect = e["room.c04_concourse"]!.def.footprint.rect;
      }),
    ],
  ];
  // The walkability tool sees rectangles only, so no pair of its own names this lap.
  cases.push(
    [
      "room_overlap",
      edited((e) => {
        e["room.c03_arrivals"]!.def.footprint = { polygon: [[110, 140], [145, 140], [145, 165], [110, 165]] };
      }),
    ],
    ["unknown_kind", edited((e) => (e["feature.counter_c07"]!.kind = "chamber"))],
    [
      "lore_budget",
      edited((e) => (e["lore.long"] = { kind: "lore", def: { tag: "long", entries: ["x".repeat(16 * 1024)] } })),
    ],
  );
  it("knows every entry kind that the shipped content uses", () => {
    const kinds = new Set<string>();
    for (const file of fs.readdirSync(CONTENT, { recursive: true, encoding: "utf8" })) {
      if (!file.endsWith(".json")) continue;
      for (const e of Object.values((read(file) as unknown as Partial<Pack>).entries ?? {})) kinds.add(e.kind);
    }
    expect(kinds.size).toBeGreaterThan(20);
    const doc = edited((e) => kinds.forEach((kind) => (e[`x.${kind}`] = { kind, def: {} })));
    const refused = errorsOf(doc).filter((i) => i.code === "unknown_kind").map((i) => i.focusId);
    // No applier owns these two: the flight code reads their packs from the build.
    expect(refused.sort()).toEqual(["x.space_fit", "x.space_mount"]);
  });
  it.each(cases)("%s", (code, doc) => {
    expect(errorsOf(doc).map((i) => i.code)).toContain(code);
    expect(analyzeStationReleaseGate(doc, null).readyForRelease).toBe(false);
  });
});

describe("the deck tools stay inside the hull (53a, B-152 and B-153)", () => {
  const WINGS: StationWingKind[] = [
    "market_wing",
    "dock_airlock",
    "repair_bay",
    "hab_quarters",
  ];
  const decksOf = (doc: JsonValue): number[] => extractStationBlueprint(doc)!.decks.map((d) => d.index);

  it("tidies a shipped deck without an error, or moves nothing and says why", () => {
    let tidied = 0;
    for (const [file, doc] of SHIPPED) {
      for (const deck of decksOf(doc)) {
        const res = autoArrangeStationDeck(doc, deck);
        if (res.error) {
          expect(res.doc, `${file} deck ${deck}`).toBe(doc);
          continue;
        }
        tidied += res.movedCount;
        expect(errorsOf(res.doc), `${file} deck ${deck}`).toEqual([]);
      }
    }
    expect(tidied).toBeGreaterThan(0);
  });

  it("keeps each room's size, and moves what stands in the room with it", () => {
    const before = extractStationBlueprint(CERES)!;
    let checked = 0;
    for (const deck of decksOf(CERES)) {
      const res = autoArrangeStationDeck(CERES, deck);
      const after = extractStationBlueprint(res.doc)!;
      for (const room of before.rooms) {
        const now = after.rooms.find((r) => r.id === room.id)!;
        expect(now.rect[2] - now.rect[0]).toBeCloseTo(room.rect[2] - room.rect[0], 6);
        expect(now.rect[3] - now.rect[1]).toBeCloseTo(room.rect[3] - room.rect[1], 6);
        const [dx, dy] = [now.rect[0] - room.rect[0], now.rect[1] - room.rect[1]];
        if (dx === 0 && dy === 0) continue;
        for (const [id, entry] of Object.entries((CERES as unknown as Pack).entries)) {
          if (entry.kind !== "feature" || entry.def.room !== room.id || !entry.def.polyline) continue;
          const moved = (res.doc as unknown as Pack).entries[id]!.def.polyline as number[][];
          const from = entry.def.polyline as number[][];
          expect(moved[0]![0]).toBeCloseTo(from[0]![0]! + dx, 6);
          expect(moved[0]![1]).toBeCloseTo(from[0]![1]! + dy, 6);
          checked += 1;
        }
      }
    }
    expect(checked).toBeGreaterThan(0);
  });

  it("stamps a wing on free ground, or refuses and says why", () => {
    let stamped = 0;
    let refused = 0;
    for (const [file, doc] of SHIPPED) {
      const bp = extractStationBlueprint(doc)!;
      for (const deck of decksOf(doc)) {
        const anchor = bp.rooms.find((r) => r.floorIndex === deck && r.access !== "restricted");
        if (!anchor) continue;
        for (const kind of WINGS) {
          const res = stampStationWingTemplate(doc, deck, kind, anchor.id);
          if (res.error) {
            expect(res.doc, file).toBe(doc);
            refused += 1;
          } else {
            expect(errorsOf(res.doc), `${file} deck ${deck} ${kind}`).toEqual([]);
            stamped += 1;
          }
        }
      }
    }
    expect(stamped).toBeGreaterThan(0);
    expect(refused).toBeGreaterThan(0);
  });

  it("duplicates a room on free ground, or refuses and says why", () => {
    let copied = 0;
    for (const [file, doc] of SHIPPED) {
      for (const room of extractStationBlueprint(doc)!.rooms) {
        const res = duplicateStationRoom(doc, room.id);
        if (!res.roomId) {
          expect(res.error, `${file} ${room.id}`).toBeTruthy();
          expect(res.doc).toBe(doc);
          continue;
        }
        copied += 1;
        // The copy has no exit yet: that is for the author to add.
        const codes = errorsOf(res.doc).filter((i) => i.focusId !== res.roomId || i.code !== "no_public_way");
        expect(codes, `${file} ${room.id}`).toEqual([]);
      }
    }
    expect(copied).toBeGreaterThan(0);
  });

  it("puts a staff lock on a new way into a restricted room", () => {
    const res = addStationExit(CERES, { from: "room.c04_concourse", to: "room.c14_dockmaster" });
    const restricted = extractStationBlueprint(CERES)!.rooms.find((r) => r.access === "restricted")!;
    const locked = addStationExit(CERES, { from: "room.c04_concourse", to: restricted.id });
    const lockOf = (r: { doc: JsonValue; exitId: string }) => (r.doc as unknown as Pack).entries[r.exitId]!.def.lock;
    expect(lockOf(locked)).toBe("staff");
    expect(lockOf(res)).toBe(
      extractStationBlueprint(CERES)!.rooms.find((r) => r.id === "room.c14_dockmaster")!.access === "restricted"
        ? "staff"
        : undefined,
    );
  });
});

describe("removing and moving a room (53a, B-155 and B-158)", () => {
  it("takes the room's counter with it, and names who and what is left without a room", () => {
    const bp = extractStationBlueprint(CERES)!;
    const overlays = buildStationOverlays(bp, null, read("cast/ceres_freeport.json"), LANE);
    const told = stationRoomRemovalWarnings(bp, overlays, "room.c07_exchange").join("; ");
    expect(told).toContain("1 feature(s) go with it");
    expect(told).toContain("port roles left without a room: exchange");

    const doc = removeStationRoom(CERES, "room.c07_exchange");
    expect((doc as unknown as Pack).entries["feature.counter_c07"]).toBeUndefined();
    expect(JSON.stringify(doc)).not.toContain("room.c07_exchange");
    expect(errorsOf(doc).map((i) => i.code)).not.toContain("dangling_feature_room");
  });

  it("turns the stair of a room that changed deck into a door, and back", () => {
    const portal = (doc: JsonValue) => (doc as unknown as Pack).entries["exit.c03_c14"]!.def.portal;
    const rect = extractStationBlueprint(CERES)!.rooms.find((r) => r.id === "room.c14_dockmaster")!.rect;
    expect(portal(CERES)).toMatchObject({ mode: "stair", dz_m: -6 });

    const up = updateStationRoomRect(CERES, "room.c14_dockmaster", rect, 1);
    expect(portal(up).mode).toBe("door");
    expect(portal(up).dz_m).toBeUndefined();

    const down = updateStationRoomRect(up, "room.c14_dockmaster", rect, 0);
    expect(portal(down)).toMatchObject({ mode: "stair", dz_m: -6 });
    expect(errorsOf(down)).toEqual([]);
  });
});
