import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { JsonValue } from "../proto";
import { emptyCatalog, type PortCatalogEntry } from "./store";
import { extractStationBlueprint, removeStationRoom, validateStationBlueprint } from "./station-layout-editor";
import {
  addPortRoom,
  analyzeStationPortAccessReadiness,
  auditStationPortBindings,
  missingPortRooms,
  optimizeStationPortAccess,
  repairStationPortBindings,
} from "./station-port-binding-audit";
import { healStationReleaseGateFull } from "./station-release-gate";

function makeSampleCatalog() {
  const cat = emptyCatalog();
  cat.ports = [
    {
      id: "ceres_port",
      venue: "Ceres Freeport",
      location: "ceres_freeport",
      area: "neighborhood.ceres_freeport",
      gallery: "neighborhood.ceres_freeport.room.c01_berth_gallery",
      rooms: {
        arrivals: "neighborhood.ceres_freeport.room.c03_arrivals",
        exchange: "neighborhood.ceres_freeport.room.c07_exchange",
        spine: "neighborhood.ceres_freeport.room.c15_maintenance",
      },
      orgs: ["freeport_exchange"],
      vendors: ["freeport_exchange", "occator"],
    },
  ];
  return cat;
}

describe("auditStationPortBindings & repairStationPortBindings", () => {
  it("passes cleanly when gallery carries port.dock and all port roles exist and connect", () => {
    const doc: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "campaign_seed" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4 }] },
        },
        "room.c01_berth_gallery": {
          kind: "room",
          def: {
            name: "Berth Gallery",
            short_desc: "Gallery.",
            desc: "Berth gallery.",
            markers: ["port.dock"],
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[0, 0], [20, 20]] },
          },
        },
        "room.c03_arrivals": {
          kind: "room",
          def: {
            name: "Arrivals",
            short_desc: "Arrivals.",
            desc: "Arrivals.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[25, 0], [45, 20]] },
          },
        },
        "room.c07_exchange": {
          kind: "room",
          def: {
            name: "Exchange",
            short_desc: "Exchange.",
            desc: "Exchange.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[50, 0], [70, 20]] },
          },
        },
        "room.c15_maintenance": {
          kind: "room",
          def: {
            name: "Maintenance Spine",
            short_desc: "Spine.",
            desc: "Spine.",
            access: "staff",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[75, 0], [95, 20]] },
          },
        },
        "exit.a": {
          kind: "exit",
          def: { from: "room.c01_berth_gallery", to: "room.c03_arrivals", names: ["In;in", "Out;out"] },
        },
        "exit.b": {
          kind: "exit",
          def: { from: "room.c03_arrivals", to: "room.c07_exchange", names: ["Exchange;x", "Arrivals;w"] },
        },
      },
    };
    const bp = extractStationBlueprint(doc);
    const cat = makeSampleCatalog();
    const rep = auditStationPortBindings(bp, cat);
    expect(rep.matchedPortId).toBe("ceres_port");
    expect(rep.vendorCount).toBe(2);
    expect(rep.errorCount).toBe(0);
    expect(rep.warningCount).toBe(0);
    expect(rep.bindingScore).toBe(100);
    expect(repairStationPortBindings(doc, bp, cat).fixedCount).toBe(0);
  });

  it("flags missing gallery dock marker and missing role room, and repairs the marker only", () => {
    const broken: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "campaign_seed" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4 }] },
        },
        "room.c01_berth_gallery": {
          kind: "room",
          def: {
            name: "Berth Gallery",
            short_desc: "Gallery.",
            desc: "Berth gallery.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[0, 0], [20, 20]] },
          },
        },
        "room.c03_arrivals": {
          kind: "room",
          def: {
            name: "Arrivals",
            short_desc: "Arrivals.",
            desc: "Arrivals.",
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[25, 0], [45, 20]] },
          },
        },
        "exit.a": {
          kind: "exit",
          def: { from: "room.c01_berth_gallery", to: "room.c03_arrivals", names: ["In;in", "Out;out"] },
        },
      },
    };
    const bp = extractStationBlueprint(broken);
    const cat = makeSampleCatalog();
    const before = auditStationPortBindings(bp, cat);
    const codes = new Set(before.findings.map((f) => f.code));
    expect(codes.has("GALLERY_MISSING_DOCK_MARKER")).toBe(true);
    expect(codes.has("MISSING_PORT_ROLE_ROOM")).toBe(true);
    expect(before.missingRoles).toBe(2);

    const { doc: fixed, fixedCount } = repairStationPortBindings(broken, bp, cat);
    expect(fixedCount).toBe(1);

    const afterBp = extractStationBlueprint(fixed);
    const after = auditStationPortBindings(afterBp, cat);
    expect(after.galleryHasDockMarker).toBe(true);
    // A port room that the station lacks is the author's to add (Q-53-21, B-055).
    expect(after.findings.map((f) => f.code)).toEqual(["MISSING_PORT_ROLE_ROOM", "MISSING_PORT_ROLE_ROOM"]);
    expect(afterBp!.rooms).toHaveLength(bp!.rooms.length);

    // Qualified exit room refs traverse cleanly during port reachability audit
    const qualifiedExitDoc: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": { kind: "structure", def: { floors: [{ index: 1, name: "Public", z_offset_m: 6, height_m: 4 }] } },
        "room.c01_berth_gallery": {
          kind: "room",
          def: { name: "Berth", markers: ["port.dock"], surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[0, 0], [20, 20]] } },
        },
        "room.c03_arrivals": {
          kind: "room",
          def: { name: "Arrivals", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[20, 0], [40, 20]] } },
        },
        "room.c07_exchange": {
          kind: "room",
          def: { name: "Exchange", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[40, 0], [60, 20]] } },
        },
        "room.c15_maintenance": {
          kind: "room",
          def: { name: "Spine", access: "staff", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[60, 0], [80, 20]] } },
        },
        "exit.q1": {
          kind: "exit",
          def: {
            from: "neighborhood.ceres_freeport.room.c01_berth_gallery",
            to: "neighborhood.ceres_freeport.room.c03_arrivals",
            names: ["In;in", "Out;out"],
          },
        },
        "exit.q2": {
          kind: "exit",
          def: {
            from: "neighborhood.ceres_freeport.room.c03_arrivals",
            to: "neighborhood.ceres_freeport.room.c07_exchange",
            names: ["Exchange;x", "Arrivals;w"],
          },
        },
      },
    };
    const qRep = auditStationPortBindings(extractStationBlueprint(qualifiedExitDoc), cat);
    expect(qRep.unreachableRoles).toBe(0);
    expect(qRep.bindingScore).toBe(100);

    // A station with no room gets none.
    const emptyStation: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": { kind: "structure", def: { floors: [{ index: 1, name: "Public", z_offset_m: 6, height_m: 4 }] } },
      },
    };
    const emptyBp = extractStationBlueprint(emptyStation);
    expect(repairStationPortBindings(emptyStation, emptyBp, cat)).toEqual({ doc: emptyStation, fixedCount: 0 });

    // The port names a gallery that is not here. The dock marker that is here may be the only one, so it stays.
    const noGallery = structuredClone(qualifiedExitDoc) as { entries: Record<string, { def: Record<string, unknown> }> };
    delete noGallery.entries["room.c01_berth_gallery"];
    delete noGallery.entries["exit.q1"];
    noGallery.entries["room.c03_arrivals"]!.def.markers = ["port.dock"];
    const noGalleryDoc = noGallery as unknown as JsonValue;
    expect(optimizeStationPortAccess(noGalleryDoc, extractStationBlueprint(noGalleryDoc), cat).doc).toEqual(noGalleryDoc);
  });

  it("adds back any port room of the shipped stations under the id that the port names (B-055)", () => {
    const content = path.resolve(__dirname, "../../../../crates/tacsim/content");
    const read = (file: string) => JSON.parse(readFileSync(path.join(content, file), "utf8")) as JsonValue;
    const lane = read("lane/ceres_phobos.json") as { entries: Record<string, { def: Partial<PortCatalogEntry> }> };
    const cat = emptyCatalog();
    cat.ports = Object.entries(lane.entries)
      .filter(([, e]) => e.def.gallery)
      .map(([id, { def }]) => ({ id, venue: id, location: "", orgs: [], vendors: [], ...def }) as PortCatalogEntry);
    expect(cat.ports.length).toBeGreaterThan(6);

    for (const port of cat.ports) {
      const doc = read(`atlas/${port.area}.json`);
      const bp = extractStationBlueprint(doc)!;
      expect(missingPortRooms(auditStationPortBindings(bp, cat)), port.id).toEqual([]);
      for (const ref of new Set([port.gallery!, ...Object.values(port.rooms ?? {})])) {
        const roomId = ref.slice(bp.packId.length + 1);
        const cut = removeStationRoom(doc, roomId);
        const missing = missingPortRooms(auditStationPortBindings(extractStationBlueprint(cut), cat));
        expect(missing.map((f) => f.roomId), ref).toEqual([roomId]);

        const added = addPortRoom(cut, missing[0]!, bp.rooms.find((r) => r.id === roomId)!.floorIndex);
        expect(added, ref).toMatchObject({ roomId });
        const joined = optimizeStationPortAccess(added.doc, extractStationBlueprint(added.doc), cat).doc;
        const after = extractStationBlueprint(joined)!;
        expect(auditStationPortBindings(after, cat).findings, ref).toEqual([]);
        const isSpine = ref === port.rooms?.spine;
        expect(after.rooms.find((r) => r.id === roomId)!.access === "restricted", ref).toBe(isSpine);
        // The spine is the staff room of the stock clerk. No repair opens a way into it, and the author is told so.
        const issues = validateStationBlueprint(after).filter((i) => i.focusId === roomId);
        expect(issues.map((i) => i.code), ref).toEqual(isSpine ? ["unreachable_room"] : []);
        const healed = extractStationBlueprint(healStationReleaseGateFull(joined, cat).doc)!;
        if (isSpine) expect(healed.exits.filter((e) => e.from === roomId || e.to === roomId), ref).toEqual([]);
      }
    }
  });

  it("says why a port room cannot be added, and leaves a room of another pack to that pack", () => {
    const doc = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: {
            footprint: [[0, 0], [15, 0], [15, 15], [0, 15]],
            floors: [{ index: 1, name: "Public Deck", z_offset_m: 6, height_m: 4 }],
          },
        },
      },
    } as unknown as JsonValue;
    const cat = makeSampleCatalog();
    cat.ports[0]!.rooms!.exchange = "neighborhood.phobos.room.p08_exchange";
    const missing = missingPortRooms(auditStationPortBindings(extractStationBlueprint(doc), cat));
    expect(missing.map((f) => f.roomId)).toEqual(["room.c01_berth_gallery", "room.c03_arrivals", "room.c15_maintenance"]);
    expect(addPortRoom(doc, missing[0]!, 1)).toEqual({
      doc,
      roomId: "",
      error: "Deck 1 has no free 20 by 10 m inside the hull.",
    });
  });

  it("detects shared role rooms, strips extra port.dock markers when no gallery is set, and optimizes idempotently", () => {
    const cat = emptyCatalog();
    cat.ports = [
      {
        id: "compact_port",
        venue: "Compact Outpost",
        location: "compact_outpost",
        area: "neighborhood.compact_outpost",
        gallery: "",
        rooms: {
          arrivals: "neighborhood.compact_outpost.room.hub",
          exchange: "neighborhood.compact_outpost.room.hub",
        },
        orgs: [],
        vendors: [],
      },
    ];
    const doc: JsonValue = {
      manifest: { id: "neighborhood.compact_outpost", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 1, name: "Deck 1", z_offset_m: 0, height_m: 4 }] },
        },
        "room.a_dock": {
          kind: "room",
          def: {
            name: "Dock A",
            markers: ["port.dock"],
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[0, 0], [15, 15]] },
          },
        },
        "room.hub": {
          kind: "room",
          def: {
            name: "Main Hub",
            markers: ["port.dock"],
            surface: { floor: ["structure.hub", 1] },
            footprint: { rect: [[20, 0], [35, 15]] },
          },
        },
        "exit.ab": {
          kind: "exit",
          def: { from: "room.a_dock", to: "room.hub", names: ["Hub;h", "Dock;d"] },
        },
      },
    };
    const bp = extractStationBlueprint(doc)!;
    const before = analyzeStationPortAccessReadiness(bp, cat);
    expect(before.sharedRoleRoomIds).toEqual(["room.hub"]);
    expect(before.extraDockMarkerRoomIds).toEqual(["room.hub"]);
    expect(before.needsOptimization).toBe(true);

    const opt = optimizeStationPortAccess(doc, bp, cat);
    expect(opt.optimized).toBe(true);
    expect(opt.extraDockMarkersStripped).toBe(1);

    const afterBp = extractStationBlueprint(opt.doc)!;
    const after = analyzeStationPortAccessReadiness(afterBp, cat);
    expect(after.extraDockMarkerRoomIds).toEqual([]);
    expect(after.readinessScore).toBe(100);

    const second = optimizeStationPortAccess(opt.doc, afterBp, cat);
    expect(second.optimized).toBe(false);
    expect(second.doc).toBe(opt.doc);
  });

  it("B-379: a way that the repair makes between two decks says where it climbs", () => {
    const room = (rect: number[][], extra = {}) => ({
      kind: "room",
      def: { name: "Room", short_desc: "A room.", desc: "A plain room.", kind: "indoor", surface: { floor: ["structure.hub", 1] }, footprint: { rect }, ...extra },
    });
    const doc: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": {
          kind: "structure",
          def: { floors: [{ index: 0, name: "Freight", z_offset_m: 0, height_m: 4.5 }, { index: 1, name: "Public", z_offset_m: 6, height_m: 4 }] },
        },
        "room.c01_berth_gallery": room([[0, 0], [20, 20]], { markers: ["port.dock"] }),
        "room.c03_arrivals": room([[20, 0], [40, 20]]),
        "room.c07_exchange": room([[40, 0], [60, 20]], { surface: { floor: ["structure.hub", 0] } }),
        "exit.a": { kind: "exit", def: { from: "room.c01_berth_gallery", to: "room.c03_arrivals", names: ["In;in", "Out;out"], portal: { mode: "door" } } },
      },
    };
    const { doc: fixed, fixedCount } = repairStationPortBindings(doc, extractStationBlueprint(doc)!, makeSampleCatalog());
    expect(fixedCount).toBe(1);
    const bp = extractStationBlueprint(fixed)!;
    const added = bp.exits.find((e) => e.id !== "exit.a")!;
    const { portal } = (fixed as { entries: Record<string, { def: { portal: { at: unknown[]; mode: string } } }> }).entries[added.id]!.def;
    expect(portal.at).toHaveLength(2);
    expect(portal.mode).not.toBe("door");
    expect(validateStationBlueprint(bp).filter((i) => i.focusId === added.id)).toEqual([]);
  });

  it("B-379: two roles in one room get one way from the gallery, and a second press changes nothing", () => {
    const room = (x: number, markers: string[] = []) => ({
      kind: "room",
      def: { name: "Room", surface: { floor: ["structure.hub", 1] }, footprint: { rect: [[x, 0], [x + 20, 20]] }, markers },
    });
    const doc: JsonValue = {
      manifest: { id: "neighborhood.ceres_freeport", version: 1, kind: "neighborhood" },
      entries: {
        "structure.hub": { kind: "structure", def: { floors: [{ index: 1, name: "Public", z_offset_m: 6, height_m: 4 }] } },
        // The first room by id is joined to nothing.
        "room.a_store": room(0),
        "room.b_gallery": room(20, ["port.dock"]),
        "room.c_office": room(40),
      },
    };
    const cat = makeSampleCatalog();
    const office = "neighborhood.ceres_freeport.room.c_office";
    cat.ports[0] = { ...cat.ports[0]!, gallery: "neighborhood.ceres_freeport.room.b_gallery", rooms: { registry: office, clearing: office } };
    const once = repairStationPortBindings(doc, extractStationBlueprint(doc), cat);
    expect(once.fixedCount).toBe(1);
    const bp = extractStationBlueprint(once.doc)!;
    expect(bp.exits.map((e) => [e.from, e.to])).toEqual([["room.b_gallery", "room.c_office"]]);
    expect(auditStationPortBindings(bp, cat).findings).toEqual([]);
    expect(repairStationPortBindings(once.doc, bp, cat)).toEqual({ doc: once.doc, fixedCount: 0 });
  });
});
